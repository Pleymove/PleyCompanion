#!/usr/bin/env python3
# Banc Pley Local : mesure des LLM locaux servis par llama.cpp (llama-server) pour PleyCompanion.
# Bibliothèque standard seulement (psutil facultatif pour la mémoire de pointe sous Windows).
# Sous-commandes :
#   resolve  : lit la release llama.cpp épinglée et les dépôts Hugging Face des candidats ; écrit resolved.json
#   engine   : télécharge et vérifie (SHA-256) un paquet llama.cpp, l'extrait
#   model    : télécharge et vérifie un modèle (et son mmproj)
#   perf     : llama-bench (traitement du prompt et génération, plusieurs nombres de threads)
#   quality  : démarre llama-server en localhost avec une clé aléatoire et passe les cas de cas.json
#   startcheck : vérifie qu'un paquet (par exemple Vulkan) démarre et répond sur une machine sans GPU
# Chaque résultat est écrit en JSON et imprimé sur une ligne « PLEY_BENCH_<TYPE> {...} » pour être relu dans le journal.

import argparse, hashlib, json, os, platform, re, secrets, shutil, socket, subprocess, sys, time, unicodedata, urllib.request, zipfile, tarfile, base64

HERE = os.path.dirname(os.path.abspath(__file__))
UA = {"User-Agent": "pley-local-bench"}


def http_json(url, token=None):
    headers = dict(UA)
    if token:
        headers["Authorization"] = f"Bearer {token}"
    with urllib.request.urlopen(urllib.request.Request(url, headers=headers), timeout=60) as r:
        return json.load(r)


def emit(kind, data):
    print(f"PLEY_BENCH_{kind} " + json.dumps(data, ensure_ascii=False, separators=(",", ":")), flush=True)


# ---------------------------------------------------------------- campagne
def campaign():
    """La campagne en cours (campagne.json) : quels modèles, quels jobs et quels modes mesurer. Une PR qui modifie le banc
    relance seulement ce qu'elle décrit, sans refaire les mesures déjà acquises."""
    path = os.path.join(HERE, "campagne.json")
    return json.load(open(path, encoding="utf-8")) if os.path.exists(path) else {}


# ---------------------------------------------------------------- resolve
def resolve(args):
    cands = json.load(open(os.path.join(HERE, "candidats.json"), encoding="utf-8"))
    tag = cands["llamaCpp"]
    token = os.environ.get("GITHUB_TOKEN")
    rel = http_json(f"https://api.github.com/repos/ggml-org/llama.cpp/releases/tags/{tag}", token)
    assets = [{"name": a["name"], "size": a["size"], "digest": a.get("digest"), "url": a["browser_download_url"]}
              for a in rel["assets"] if re.search(r"(win|ubuntu)", a["name"])]
    out = {"llamaCpp": {"tag": tag, "commit": rel.get("target_commitish"), "published": rel.get("published_at"), "assets": assets}, "modeles": []}
    for m in cands["modeles"]:
        found = None
        for repo in m["depots"]:
            try:
                info = http_json(f"https://huggingface.co/api/models/{repo}")
                tree = http_json(f"https://huggingface.co/api/models/{repo}/tree/{info['sha']}?recursive=true")
            except Exception as e:  # dépôt absent ou privé
                print(f"  {m['id']}: {repo} indisponible ({e})")
                continue
            files = [f for f in tree if f.get("type") == "file" and f["path"].lower().endswith(".gguf")]
            mains = [f for f in files if not re.search(r"mmproj|mtp-|draft", f["path"], re.I)]
            pick = None
            for q in m["quant"]:
                cand = [f for f in mains if q.lower() in f["path"].lower() and "/" not in f["path"]] or [f for f in mains if q.lower() in f["path"].lower()]
                if cand:
                    pick = sorted(cand, key=lambda f: f["size"])[0]
                    break
            if not pick:
                print(f"  {m['id']}: {repo} n'a pas {m['quant']} ({[f['path'] for f in mains][:8]})")
                continue
            mm = None
            if m["vision"]:
                projs = [f for f in files if "mmproj" in f["path"].lower()]
                for pref in ["q8_0", "f16", "bf16", ""]:
                    c = [f for f in projs if pref in f["path"].lower()]
                    if c:
                        mm = sorted(c, key=lambda f: f["size"])[0]
                        break
            lic = (info.get("cardData") or {}).get("license")
            def entry(f):
                return None if f is None else {"file": f["path"], "size": f["size"], "sha256": (f.get("lfs") or {}).get("oid")}
            found = {"id": m["id"], "nom": m["nom"], "vision": m["vision"] and mm is not None, "repo": repo, "revision": info["sha"],
                     "license": lic, "gguf": entry(pick), "mmproj": entry(mm), "allFiles": [f["path"] for f in files]}
            break
        if found:
            out["modeles"].append(found)
            print(f"OK  {m['id']}: {found['repo']}@{found['revision'][:10]} {found['gguf']['file']} {found['gguf']['size']/1e9:.2f} Go"
                  + (f" + {found['mmproj']['file']} {found['mmproj']['size']/1e6:.0f} Mo" if found["mmproj"] else "") + f" licence={found['license']}")
        else:
            print(f"ABSENT {m['id']}")
            out["modeles"].append({"id": m["id"], "nom": m["nom"], "absent": True})
    json.dump(out, open(args.out, "w", encoding="utf-8"), ensure_ascii=False, indent=1)
    emit("RESOLVED", out)
    present = [m["id"] for m in out["modeles"] if not m.get("absent")]
    camp = campaign()
    if camp.get("actif") is False:
        # Aucune mesure en cours : une PR qui pousse du code ne relance pas le banc pour rien.
        present = []
        camp = {**camp, "arm64": False, "moteurs": False}
    elif camp.get("modeles"):
        present = [i for i in present if i in camp["modeles"]]
    print(f"campagne : {camp.get('nom', 'complète')} : {present}")
    if os.environ.get("GITHUB_OUTPUT"):
        with open(os.environ["GITHUB_OUTPUT"], "a") as fh:
            fh.write("models=" + json.dumps(present) + "\n")
            fh.write("arm64=" + ("true" if camp.get("arm64", True) else "false") + "\n")
            fh.write("engines=" + ("true" if camp.get("moteurs", True) else "false") + "\n")


# ---------------------------------------------------------------- downloads
def download(url, dest, size=None, sha256=None):
    os.makedirs(os.path.dirname(dest) or ".", exist_ok=True)
    if os.path.exists(dest) and size and os.path.getsize(dest) == size:
        pass
    else:
        t0 = time.time()
        for attempt in range(4):
            try:
                with urllib.request.urlopen(urllib.request.Request(url, headers=UA), timeout=120) as r, open(dest + ".part", "wb") as fh:
                    shutil.copyfileobj(r, fh, 8 << 20)
                os.replace(dest + ".part", dest)
                break
            except Exception as e:
                print(f"  téléchargement {url} : {e} (essai {attempt + 1})")
                time.sleep(10 * (attempt + 1))
        else:
            raise SystemExit(f"échec du téléchargement {url}")
        print(f"  {os.path.basename(dest)} : {os.path.getsize(dest)/1e6:.0f} Mo en {time.time()-t0:.0f} s")
    if size and os.path.getsize(dest) != size:
        raise SystemExit(f"taille inattendue pour {dest}")
    if sha256:
        h = hashlib.sha256()
        with open(dest, "rb") as fh:
            for chunk in iter(lambda: fh.read(8 << 20), b""):
                h.update(chunk)
        if h.hexdigest() != sha256.removeprefix("sha256:"):
            raise SystemExit(f"SHA-256 inattendu pour {dest}")
        print(f"  SHA-256 vérifié : {os.path.basename(dest)}")


def engine(args):
    res = json.load(open(args.resolved, encoding="utf-8"))
    wanted = [a for a in res["llamaCpp"]["assets"] if re.fullmatch(args.asset, a["name"])]
    if not wanted:
        raise SystemExit(f"aucun paquet ne correspond à {args.asset} : {[a['name'] for a in res['llamaCpp']['assets']]}")
    for a in wanted:
        dest = os.path.join(args.dir, "_dl", a["name"])
        download(a["url"], dest, a["size"], a["digest"])
        if a["name"].endswith(".zip"):
            with zipfile.ZipFile(dest) as z:
                z.extractall(args.dir)
        else:
            with tarfile.open(dest) as t:
                t.extractall(args.dir)
    listing = []
    for root, _, files in os.walk(args.dir):
        if "_dl" in root:
            continue
        for f in files:
            p = os.path.join(root, f)
            listing.append((os.path.relpath(p, args.dir), os.path.getsize(p)))
    emit("ENGINE", {"assets": [{k: a[k] for k in ("name", "size", "digest")} for a in wanted],
                    "files": sorted(listing), "extractedBytes": sum(s for _, s in listing)})


def find_exe(root, name):
    for r, _, files in os.walk(root):
        for f in files:
            if f in (name, name + ".exe"):
                p = os.path.join(r, f)
                if os.name != "nt":
                    os.chmod(p, 0o755)
                return p
    raise SystemExit(f"{name} introuvable dans {root}")


def model_files(res, mid):
    m = next(x for x in res["modeles"] if x["id"] == mid)
    return m


def model(args):
    res = json.load(open(args.resolved, encoding="utf-8"))
    m = model_files(res, args.model)
    for key in ("gguf", "mmproj"):
        f = m.get(key)
        if f:
            download(f"https://huggingface.co/{m['repo']}/resolve/{m['revision']}/{f['file']}", os.path.join(args.dir, os.path.basename(f["file"])), f["size"], f["sha256"])


# ---------------------------------------------------------------- perf
def perf(args):
    if not campaign().get("debit", True):
        print("débit déjà mesuré : pas dans cette campagne")
        return
    res = json.load(open(args.resolved, encoding="utf-8"))
    m = model_files(res, args.model)
    bench = find_exe(args.engine, "llama-bench")
    gguf = os.path.join(args.models, os.path.basename(m["gguf"]["file"]))
    cmd = [bench, "-m", gguf, "-p", "512", "-n", "64", "-t", args.threads, "-r", "2", "-o", "json"]
    print(" ".join(cmd), flush=True)
    t0 = time.time()
    p = subprocess.run(cmd, capture_output=True, text=True, timeout=3600)
    print(p.stderr[-3000:])
    # llama-bench écrit parfois des lignes de chargement avant le tableau JSON sur la sortie standard : on garde le tableau.
    out = p.stdout
    first = re.search(r"\[\s*\{", out)
    start, end = (first.start() if first else -1), out.rfind("]")
    def parse():
        try:
            return json.loads(out[start:end + 1])
        except Exception:
            # Sous Windows x64, llama-bench peut quitter avant d'écrire le « ] » final (constaté sur b12939) :
            # les mesures sont complètes, seul le crochet manque.
            return json.loads(out[start:].rstrip().rstrip(",") + "\n]")
    try:
        if start < 0:
            raise ValueError("pas de tableau")
        rows = parse()
        print(f"llama-bench : code de sortie {p.returncode}, {len(rows)} mesures lues")
    except Exception:
        print("début de la sortie :", out[:1500])
        print("fin de la sortie :", out[-1500:])
        raise SystemExit("llama-bench n'a pas rendu de JSON")
    out = {"model": args.model, "runner": args.runner, "cpu": cpu_name(), "logicalCpus": os.cpu_count(), "seconds": round(time.time() - t0),
           "rows": [{"threads": r.get("n_threads"), "prompt": r.get("n_prompt"), "gen": r.get("n_gen"), "tps": round(r.get("avg_ts", 0), 2),
                     "backend": r.get("backends"), "size": r.get("model_size"), "type": r.get("model_type")} for r in rows]}
    emit("PERF", out)
    json.dump(out, open(args.out, "w"), indent=1)


def cpu_name():
    try:
        if os.name == "nt":
            return subprocess.run(["powershell", "-NoProfile", "-Command", "(Get-CimInstance Win32_Processor).Name"], capture_output=True, text=True).stdout.strip()
        return next(l.split(":", 1)[1].strip() for l in open("/proc/cpuinfo") if l.startswith("model name"))
    except Exception:
        return platform.processor()


# ---------------------------------------------------------------- quality
def fold(s):
    s = unicodedata.normalize("NFKD", s.lower().replace("’", "'").replace(" ", " ").replace(" ", " "))
    return "".join(c for c in s if not unicodedata.combining(c))


FRENCH = {"le", "la", "les", "de", "des", "du", "un", "une", "et", "est", "en", "pour", "que", "qui", "dans", "sur", "pas", "vous", "tu", "il", "ce", "a", "au", "avec", "clique", "ton", "ta", "tes", "votre", "sont", "c'est"}
ENGLISH = {"the", "is", "and", "you", "to", "of", "it", "that", "this", "click", "your", "are", "with", "on", "for"}


def is_french(text):
    words = re.findall(r"[a-zàâçéèêëîïôûùüÿœ']+", text.lower())
    fr = sum(w in FRENCH for w in words)
    en = sum(w in ENGLISH for w in words)
    return fr >= en


POINT = re.compile(r"\[POINT:\s*(-?\d+)\s*,\s*(-?\d+)")
POINT_TEXT = re.compile(r"\[POINT:[^\]|]*\|([^\]]*)\]")

COMPACT_PROMPT = (
    "Tu es Pley, l'assistant vocal de PleyCompanion sur ce PC Windows. Réponds toujours en français, en une ou deux phrases courtes "
    "faites pour être lues à voix haute : pas de liste, pas de Markdown, pas d'emoji.\n"
    "Si la question concerne l'écran, regarde la capture. Pour montrer un élément, commence ta réponse par "
    "[POINT:x,y:nom court|texte exact affiché] où x et y sont les coordonnées en pixels du centre de l'élément dans la capture "
    "(origine en haut à gauche). Si montrer n'aide pas, commence par [POINT:none].\n"
    "Quand on te demande d'ouvrir une application, un site ou un dossier, de chercher sur le web ou un fichier, de régler le volume, "
    "de contrôler la musique ou de faire défiler, appelle l'outil correspondant au lieu d'expliquer."
)


class Server:
    def __init__(self, engine_dir, gguf, mmproj, threads, ctx, extra):
        self.key = secrets.token_hex(16)
        s = socket.socket()
        s.bind(("127.0.0.1", 0))
        self.port = s.getsockname()[1]
        s.close()
        exe = find_exe(engine_dir, "llama-server")
        self.cmd = [exe, "-m", gguf, "--host", "127.0.0.1", "--port", str(self.port), "--api-key", self.key, "-c", str(ctx),
                    "-t", str(threads), "--parallel", "1", "--no-webui", "--jinja"] + (["--mmproj", mmproj] if mmproj else []) + extra
        print("serveur : " + " ".join(c if c != self.key else "<clé>" for c in self.cmd), flush=True)
        self.log = open("server.log", "w", encoding="utf-8", errors="replace")
        t0 = time.time()
        self.proc = subprocess.Popen(self.cmd, stdout=self.log, stderr=subprocess.STDOUT)
        while True:
            if self.proc.poll() is not None:
                raise SystemExit("llama-server s'est arrêté au démarrage : " + open("server.log", encoding="utf-8", errors="replace").read()[-3000:])
            try:
                with urllib.request.urlopen(f"http://127.0.0.1:{self.port}/health", timeout=5) as r:
                    if r.status == 200:
                        break
            except Exception:
                pass
            if time.time() - t0 > 600:
                raise SystemExit("llama-server ne répond pas après 10 min")
            time.sleep(0.5)
        self.load_seconds = round(time.time() - t0, 2)
        print(f"serveur prêt en {self.load_seconds} s", flush=True)

    def peak_memory(self):
        try:
            import psutil
            mi = psutil.Process(self.proc.pid).memory_info()
            return getattr(mi, "peak_wset", None) or getattr(mi, "rss", None)
        except Exception:
            return None

    def current_memory(self):
        try:
            import psutil
            return psutil.Process(self.proc.pid).memory_info().rss
        except Exception:
            return None

    def chat(self, messages, tools=None, max_tokens=256, timeout=900):
        body = {"messages": messages, "stream": True, "max_tokens": max_tokens, "temperature": 0.2, "top_p": 0.9, "seed": 42,
                "chat_template_kwargs": {"enable_thinking": False}, "timings_per_token": False, "cache_prompt": True,
                "stream_options": {"include_usage": True}}
        if tools:
            body["tools"] = tools
        req = urllib.request.Request(f"http://127.0.0.1:{self.port}/v1/chat/completions", data=json.dumps(body).encode(),
                                     headers={"Content-Type": "application/json", "Authorization": f"Bearer {self.key}", **UA})
        t0 = time.time()
        first = None
        text, reasoning, calls, timings, usage = "", "", {}, None, None
        try:
            with urllib.request.urlopen(req, timeout=timeout) as r:
                for raw in r:
                    line = raw.decode("utf-8", "replace").strip()
                    if not line.startswith("data:"):
                        continue
                    data = line[5:].strip()
                    if data == "[DONE]":
                        break
                    chunk = json.loads(data)
                    timings = chunk.get("timings") or timings
                    usage = chunk.get("usage") or usage
                    for ch in chunk.get("choices", []):
                        d = ch.get("delta") or {}
                        if (d.get("content") or d.get("tool_calls") or d.get("reasoning_content")) and first is None:
                            first = time.time() - t0
                        text += d.get("content") or ""
                        reasoning += d.get("reasoning_content") or ""
                        for tc in d.get("tool_calls") or []:
                            c = calls.setdefault(tc.get("index", 0), {"name": "", "arguments": ""})
                            fn = tc.get("function") or {}
                            c["name"] += fn.get("name") or ""
                            c["arguments"] += fn.get("arguments") or ""
        except urllib.error.HTTPError as e:
            return {"error": f"HTTP {e.code}: {e.read().decode('utf-8', 'replace')[:400]}", "seconds": round(time.time() - t0, 2)}
        except Exception as e:
            return {"error": str(e)[:400], "seconds": round(time.time() - t0, 2)}
        return {"text": text, "reasoning": len(reasoning), "calls": list(calls.values()), "seconds": round(time.time() - t0, 2),
                "firstTokenSeconds": round(first, 2) if first else None,
                "promptTokens": (timings or {}).get("prompt_n"), "promptMs": (timings or {}).get("prompt_ms"),
                "genTokens": (timings or {}).get("predicted_n"), "genTps": (timings or {}).get("predicted_per_second"),
                "promptTps": (timings or {}).get("prompt_per_second"), "cachedTokens": (timings or {}).get("cache_n")}

    def stop(self):
        self.proc.terminate()
        try:
            self.proc.wait(30)
        except Exception:
            self.proc.kill()
        self.log.close()


def check_expected(text, case):
    t = fold(text)
    ok = all(re.search(fold(p), t) for p in case.get("attendu", []))
    ok = ok and not any(re.search(fold(p), t) for p in case.get("interdit", []))
    if "maxMots" in case:
        ok = ok and len(re.findall(r"\S+", re.sub(r"\[POINT:[^\]]*\]", "", text))) <= case["maxMots"]
    return ok


def check_tool(result, case):
    calls = result.get("calls") or []
    if case["outil"] is None:
        return not calls and check_expected(result.get("text", ""), case)
    for c in calls:
        if c["name"] != case["outil"]:
            continue
        try:
            a = json.loads(c["arguments"] or "{}")
        except Exception:
            return False
        return all(re.search(fold(v), fold(str(a.get(k, "")))) for k, v in case.get("args", {}).items())
    return False


def uia_lines(elements):
    lines = []
    for i, e in enumerate(elements, 1):
        x0, y0, x1, y1 = e["box"]
        lines.append(f"{i}. {e['role']} « {e['name'][:60]} » centre ({(x0 + x1)//2},{(y0 + y1)//2})")
    return "[Éléments de l'écran lus par l'accessibilité Windows et l'OCR, coordonnées en pixels de la capture 1280x800 :\n" + "\n".join(lines) + "]"


def point_hit(text, box, margin=6):
    m = POINT.search(text)
    if not m:
        return False, None
    x, y = int(m.group(1)), int(m.group(2))
    x0, y0, x1, y1 = box
    return (x0 - margin <= x <= x1 + margin and y0 - margin <= y <= y1 + margin), [x, y]


def quality(args):
    res = json.load(open(args.resolved, encoding="utf-8"))
    m = model_files(res, args.model)
    cases = json.load(open(os.path.join(HERE, "cas.json"), encoding="utf-8"))
    tools = json.load(open(os.path.join(HERE, "tools.json"), encoding="utf-8"))
    full_prompt = open(os.path.join(HERE, "system-prompt-fr.txt"), encoding="utf-8").read()
    truth = json.load(open(os.path.join(HERE, "ecrans", "verite-terrain.json"), encoding="utf-8"))
    gguf = os.path.join(args.models, os.path.basename(m["gguf"]["file"]))
    mmproj = os.path.join(args.models, os.path.basename(m["mmproj"]["file"])) if m.get("mmproj") else None
    extra = args.extra.split() if args.extra else []
    camp = campaign().get("qualite", {})
    if mmproj and camp.get("imageMaxTokens"):
        # Comme PleyCompanion : moins de jetons par image, la capture garde sa taille et ses coordonnées.
        extra += ["--image-max-tokens", str(camp["imageMaxTokens"])]
    srv = Server(args.engine, gguf, mmproj, args.threads, args.ctx, extra)
    out = {"model": args.model, "runner": args.runner, "cpu": cpu_name(), "threads": args.threads, "loadSeconds": srv.load_seconds,
           "memoryAfterLoad": srv.current_memory(), "file": m["gguf"], "mmproj": m.get("mmproj"), "cases": []}
    sections = set((args.sections or camp.get("sections") or "texte,outils,vision").split(","))
    tool_modes = camp.get("outils") or ["complet", "compact"]
    vision_modes = camp.get("vision") or ["image", "image-768", "image+uia", "uia"]
    out["campagne"] = campaign().get("nom")

    def record(section, case_id, mode, result, ok, extra_fields=None):
        row = {"section": section, "id": case_id, "mode": mode, "ok": bool(ok), **{k: v for k, v in result.items() if k != "text"},
               "text": (result.get("text") or "")[:300]}
        if extra_fields:
            row.update(extra_fields)
        out["cases"].append(row)
        print(f"[{section}/{mode}] {case_id}: {'OK ' if ok else 'NON'} {result.get('seconds')} s "
              f"(1er jeton {result.get('firstTokenSeconds')} s, prompt {result.get('promptTokens')} jetons dont {result.get('cachedTokens')} en cache, "
              f"{result.get('genTps') and round(result['genTps'], 1)} j/s) {result.get('error') or ''} → {(result.get('text') or '')[:160]!r} {result.get('calls') or ''}", flush=True)

    if "texte" in sections:
        for c in cases["texte"]:
            r = srv.chat([{"role": "system", "content": COMPACT_PROMPT}, {"role": "user", "content": c["question"]}], max_tokens=200)
            ok = "error" not in r and check_expected(r["text"], c) and is_french(r["text"])
            record("texte", c["id"], "compact", r, ok, {"french": is_french(r.get("text", ""))})
    if "prechauffage" in sections:
        # PleyCompanion prépare le prompt système et les outils dès que le serveur est prêt (une demande d'un jeton) :
        # la première vraie question ne paie plus leur lecture.
        r = srv.chat([{"role": "system", "content": COMPACT_PROMPT}, {"role": "user", "content": "Bonjour"}], tools=tools, max_tokens=1)
        record("prechauffage", "systeme+outils", "compact", r, "error" not in r)
    if "outils" in sections:
        for mode, prompt in [(k, v) for k, v in (("complet", full_prompt), ("compact", COMPACT_PROMPT)) if k in tool_modes]:
            for c in cases["outils"]:
                r = srv.chat([{"role": "system", "content": prompt}, {"role": "user", "content": c["question"]}], tools=tools, max_tokens=200)
                record("outils", c["id"], mode, r, "error" not in r and check_tool(r, c))
    if "vision" in sections:
        modes = [v for v in vision_modes if v == "uia" or m.get("vision")]
        for mode in modes:
            for c in cases["vision"]:
                elements = truth[c["ecran"]]
                if mode == "uia" and "cible" not in c:
                    continue  # la lecture d'un texte demande l'OCR complet de l'écran, hors de ce cas
                if mode == "image+uia" and "cible" not in c:
                    continue
                content = []
                scale = 0.6 if mode == "image-768" else 1.0
                label = f"capture de l'écran principal, focus principal (image dimensions: {int(1280 * scale)}x{int(800 * scale)} pixels)"
                if mode.startswith("image") or mode == "app":
                    folder = os.path.join(HERE, "ecrans", "petit") if mode == "image-768" else os.path.join(HERE, "ecrans")
                    b64 = base64.b64encode(open(os.path.join(folder, c["ecran"] + ".png"), "rb").read()).decode()
                    content.append({"type": "text", "text": label})
                    content.append({"type": "image_url", "image_url": {"url": "data:image/png;base64," + b64}})
                q = c["question"]
                if "uia" in mode or mode == "app":
                    # « app » : ce que PleyCompanion envoie au modèle local, la capture et la liste des éléments, pour
                    # toutes les questions (montrer et lire).
                    q += "\n\n" + uia_lines(elements)
                content.append({"type": "text", "text": q})
                r = srv.chat([{"role": "system", "content": COMPACT_PROMPT}, {"role": "user", "content": content}], max_tokens=160)
                if "cible" in c:
                    box = [round(v * scale) for v in next(e["box"] for e in elements if e["id"] == c["cible"])]
                    ok, pt = point_hit(r.get("text", ""), box)
                    # PleyCompanion recale le pointeur sur le texte visible donné après « | » (OCR) : un texte exact rattrape
                    # des coordonnées approximatives. On note les deux.
                    target = next(e["name"] for e in elements if e["id"] == c["cible"])
                    tm = POINT_TEXT.search(r.get("text", ""))
                    text_ok = bool(tm) and len(fold(tm.group(1).strip())) >= 3 and (fold(tm.group(1).strip()) in fold(target) or fold(target) in fold(tm.group(1).strip()))
                    record("vision", c["id"], mode, r, ok and "error" not in r, {"point": pt, "box": box, "textOk": text_ok, "okWithSnap": (ok or text_ok) and "error" not in r})
                else:
                    record("vision", c["id"], mode, r, "error" not in r and check_expected(r.get("text", ""), c))
    out["peakMemory"] = srv.peak_memory()
    srv.stop()
    summary = {}
    for row in out["cases"]:
        k = f"{row['section']}/{row['mode']}"
        s = summary.setdefault(k, {"ok": 0, "n": 0, "seconds": 0.0})
        s["ok"] += row["ok"]
        s["n"] += 1
        s["seconds"] += row.get("seconds") or 0
        if "okWithSnap" in row:
            s["okWithSnap"] = s.get("okWithSnap", 0) + row["okWithSnap"]
    for s in summary.values():
        s["meanSeconds"] = round(s.pop("seconds") / max(s["n"], 1), 1)
    out["summary"] = summary
    emit("QUALITY", out)
    json.dump(out, open(args.out, "w", encoding="utf-8"), ensure_ascii=False, indent=1)
    for k, s in summary.items():
        print(f"RÉSUMÉ {args.model} {k}: {s['ok']}/{s['n']}" + (f" (avec recalage sur le texte : {s['okWithSnap']}/{s['n']})" if "okWithSnap" in s else "") + f" en {s['meanSeconds']} s par cas")
    print(f"mémoire de pointe : {out['peakMemory'] and round(out['peakMemory']/2**30, 2)} Gio ; chargement {srv.load_seconds} s")


def startcheck(args):
    """Le paquet démarre-t-il sur cette machine (par exemple le paquet Vulkan sans GPU) et répond-il ?"""
    res = json.load(open(args.resolved, encoding="utf-8"))
    m = model_files(res, args.model)
    gguf = os.path.join(args.models, os.path.basename(m["gguf"]["file"]))
    out = {"package": args.label, "runner": args.runner}
    try:
        srv = Server(args.engine, gguf, None, args.threads, 4096, args.extra.split() if args.extra else [])
        r = srv.chat([{"role": "user", "content": "Dis bonjour en un mot."}], max_tokens=16)
        out.update({"started": True, "loadSeconds": srv.load_seconds, "answer": r.get("text"), "error": r.get("error"),
                    "log": [l for l in open("server.log", encoding="utf-8", errors="replace").read().splitlines() if re.search(r"vulkan|cuda|device|backend|ggml_", l, re.I)][:25]})
        srv.stop()
    except SystemExit as e:
        out.update({"started": False, "error": str(e)[-1500:]})
    emit("STARTCHECK", out)


def main():
    p = argparse.ArgumentParser()
    sub = p.add_subparsers(dest="cmd", required=True)
    a = sub.add_parser("resolve"); a.add_argument("--out", default="resolved.json")
    a = sub.add_parser("engine"); a.add_argument("--resolved", default="resolved.json"); a.add_argument("--asset", required=True); a.add_argument("--dir", required=True)
    a = sub.add_parser("model"); a.add_argument("--resolved", default="resolved.json"); a.add_argument("--model", required=True); a.add_argument("--dir", required=True)
    for name in ("perf", "quality", "startcheck"):
        a = sub.add_parser(name)
        a.add_argument("--resolved", default="resolved.json"); a.add_argument("--model", required=True)
        a.add_argument("--engine", required=True); a.add_argument("--models", required=True)
        a.add_argument("--runner", default=os.environ.get("RUNNER_LABEL", platform.platform()))
        a.add_argument("--threads", default="4"); a.add_argument("--out", default=f"{name}.json")
        a.add_argument("--ctx", type=int, default=16384); a.add_argument("--extra", default="")
        a.add_argument("--sections", default=None); a.add_argument("--label", default="")
    args = p.parse_args()
    {"resolve": resolve, "engine": engine, "model": model, "perf": perf, "quality": quality, "startcheck": startcheck}[args.cmd](args)


if __name__ == "__main__":
    main()
