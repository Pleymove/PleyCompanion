#!/usr/bin/env python3
# Recherche Pley Local (décembre 2026) : banc isolé, hors application. Il ne modifie rien dans PleyCompanion.
# Reprend les cas de la PR #81 (cas.json, outils réels, captures et vérité terrain) et ajoute :
#   - les modèles MoE récents (gpt-oss 20B, Gemma 4 26B A4B, Qwen3.6 35B A3B, Qwen4 35B A3B) ;
#   - des mesures de service : chargement à froid et à chaud, premier jeton avec et sans cache de prompt,
#     vitesse de lecture du prompt, génération, mémoire, charge CPU, stabilité sur une longue série ;
#   - des cas de rédaction, consignes, raisonnement, JSON structuré et enchaînements d'outils simulés.
# Bibliothèque standard + psutil. Chaque résultat est écrit en JSON et imprimé « PLEY_BENCH_<TYPE> {...} ».
# Sous-commandes : resolve, engine, model, flags, perf, serve, quality.

import argparse, base64, hashlib, json, os, platform, random, re, secrets, shutil, socket, string, subprocess, sys, tarfile, time
import unicodedata, urllib.error, urllib.request, zipfile

HERE = os.path.dirname(os.path.abspath(__file__))
UA = {"User-Agent": "pley-local-research-bench"}


def emit(kind, data):
    print(f"PLEY_BENCH_{kind} " + json.dumps(data, ensure_ascii=False, separators=(",", ":")), flush=True)


def http_json(url, token=None):
    headers = dict(UA)
    if token:
        headers["Authorization"] = f"Bearer {token}"
    with urllib.request.urlopen(urllib.request.Request(url, headers=headers), timeout=60) as r:
        return json.load(r)


def candidates():
    return json.load(open(os.path.join(HERE, "candidats.json"), encoding="utf-8"))


# ------------------------------------------------------------------------------------------------ resolve
SPLIT = re.compile(r"-(\d{5})-of-(\d{5})\.gguf$", re.I)


def resolve(args):
    cands = candidates()
    token = os.environ.get("GITHUB_TOKEN")
    if cands["llamaCpp"] == "latest":
        rel = http_json("https://api.github.com/repos/ggml-org/llama.cpp/releases?per_page=5", token)[0]
    else:
        rel = http_json(f"https://api.github.com/repos/ggml-org/llama.cpp/releases/tags/{cands['llamaCpp']}", token)
    assets = [{"name": a["name"], "size": a["size"], "digest": a.get("digest"), "url": a["browser_download_url"]}
              for a in rel["assets"] if re.search(r"(win|ubuntu)", a["name"])]
    out = {"llamaCpp": {"tag": rel["tag_name"], "commit": rel.get("target_commitish"), "published": rel.get("published_at"), "assets": assets},
           "modeles": []}
    print(f"llama.cpp : {rel['tag_name']} publiée {rel.get('published_at')}")
    only = set(args.only.split(",")) if args.only else None
    for m in cands["modeles"]:
        if only and m["id"] not in only:
            continue
        found = None
        for repo in m["depots"]:
            try:
                info = http_json(f"https://huggingface.co/api/models/{repo}")
                tree = http_json(f"https://huggingface.co/api/models/{repo}/tree/{info['sha']}?recursive=true")
            except Exception as e:
                print(f"  {m['id']}: {repo} indisponible ({e})")
                continue
            files = [f for f in tree if f.get("type") == "file" and f["path"].lower().endswith(".gguf")]
            mains = [f for f in files if not re.search(r"mmproj|(^|/)mtp|draft|(^|/)engram/|imatrix", f["path"], re.I)]
            pick = None
            for q in m["quant"]:
                hits = [f for f in mains if re.search(r"(^|[-_./])" + re.escape(q.lower()) + r"([-_.]|$)", f["path"].lower())]
                groups = {}
                for f in hits:
                    key = SPLIT.sub("", f["path"])
                    groups.setdefault(key, []).append(f)
                options = []
                for key, parts in groups.items():
                    parts.sort(key=lambda f: f["path"])
                    weights = parts[:-1] if (m.get("engramSepare") and len(parts) > 1) else parts
                    wbytes = sum(f["size"] for f in weights)
                    if wbytes <= m.get("maxGo", 99) * 1e9:
                        options.append((wbytes, parts))
                if options:
                    pick = sorted(options, key=lambda o: o[0])[0]
                    print(f"  {m['id']}: {repo} {q} -> {[p['path'] for p in pick[1]]}")
                    break
                elif hits:
                    print(f"  {m['id']}: {repo} {q} trop lourd ({[(f['path'], round(f['size']/1e9, 1)) for f in hits]})")
            if not pick:
                print(f"  {m['id']}: {repo} sans quantification retenue parmi {m['quant']} ({[f['path'] for f in mains][:12]})")
                continue
            mm = None
            if m["vision"]:
                projs = [f for f in files if "mmproj" in f["path"].lower()]
                for pref in ["f16", "bf16", "q8_0", ""]:
                    c = [f for f in projs if pref in f["path"].lower()]
                    if c:
                        mm = sorted(c, key=lambda f: f["size"])[0]
                        break

            def entry(f):
                return {"file": f["path"], "size": f["size"], "sha256": (f.get("lfs") or {}).get("oid")}
            card = info.get("cardData") or {}
            found = {"id": m["id"], "nom": m["nom"], "vision": bool(m["vision"] and mm), "repo": repo, "revision": info["sha"],
                     "license": card.get("license"), "licenseName": card.get("license_name"), "baseModel": card.get("base_model"),
                     "parts": [entry(f) for f in pick[1]], "weightsBytes": pick[0], "mmproj": entry(mm) if mm else None,
                     "kwargs": m.get("kwargs", {}), "extra": m.get("extra", []), "extraSiDispo": m.get("extraSiDispo", []),
                     "allFiles": [f["path"] for f in files][:200]}
            break
        if found:
            out["modeles"].append(found)
            print(f"OK  {m['id']}: {found['repo']}@{found['revision'][:10]} poids {found['weightsBytes']/1e9:.2f} Go, "
                  f"total {sum(p['size'] for p in found['parts'])/1e9:.2f} Go, licence={found['license']} {found['licenseName'] or ''}")
        else:
            print(f"ABSENT {m['id']}")
    json.dump(out, open(args.out, "w", encoding="utf-8"), ensure_ascii=False, indent=1)
    emit("RESOLVED", {**out, "modeles": [{k: v for k, v in x.items() if k != "allFiles"} for x in out["modeles"]]})
    if os.environ.get("GITHUB_OUTPUT"):
        with open(os.environ["GITHUB_OUTPUT"], "a") as fh:
            fh.write("models=" + json.dumps([x["id"] for x in out["modeles"]]) + "\n")
            fh.write("tag=" + rel["tag_name"] + "\n")


# ------------------------------------------------------------------------------------------------ downloads
def download(url, dest, size=None, sha256=None):
    os.makedirs(os.path.dirname(dest) or ".", exist_ok=True)
    if not (os.path.exists(dest) and size and os.path.getsize(dest) == size):
        t0 = time.time()
        for attempt in range(5):
            try:
                with urllib.request.urlopen(urllib.request.Request(url, headers=UA), timeout=180) as r, open(dest + ".part", "wb") as fh:
                    shutil.copyfileobj(r, fh, 16 << 20)
                os.replace(dest + ".part", dest)
                break
            except Exception as e:
                print(f"  téléchargement {url} : {e} (essai {attempt + 1})", flush=True)
                time.sleep(15 * (attempt + 1))
        else:
            raise SystemExit(f"échec du téléchargement {url}")
        dt = time.time() - t0
        print(f"  {os.path.basename(dest)} : {os.path.getsize(dest)/1e6:.0f} Mo en {dt:.0f} s", flush=True)
    if size and os.path.getsize(dest) != size:
        raise SystemExit(f"taille inattendue pour {dest}")
    if sha256:
        h = hashlib.sha256()
        with open(dest, "rb") as fh:
            for chunk in iter(lambda: fh.read(16 << 20), b""):
                h.update(chunk)
        if h.hexdigest() != sha256.removeprefix("sha256:"):
            raise SystemExit(f"SHA-256 inattendu pour {dest}")
        print(f"  SHA-256 vérifié : {os.path.basename(dest)}", flush=True)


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
    emit("ENGINE", {"tag": res["llamaCpp"]["tag"], "assets": [{k: a[k] for k in ("name", "size", "digest")} for a in wanted]})


def find_exe(root, name):
    for r, _, files in os.walk(root):
        for f in files:
            if f in (name, name + ".exe"):
                p = os.path.join(r, f)
                if os.name != "nt":
                    os.chmod(p, 0o755)
                return p
    raise SystemExit(f"{name} introuvable dans {root}")


def model_entry(res, mid):
    return next(x for x in res["modeles"] if x["id"] == mid)


def model(args):
    res = json.load(open(args.resolved, encoding="utf-8"))
    m = model_entry(res, args.model)
    for f in m["parts"] + ([m["mmproj"]] if m.get("mmproj") else []):
        download(f"https://huggingface.co/{m['repo']}/resolve/{m['revision']}/{f['file']}", os.path.join(args.dir, os.path.basename(f["file"])),
                 f["size"], f["sha256"])


def gguf_path(args, m):
    return os.path.join(args.models, os.path.basename(m["parts"][0]["file"]))


def mmproj_path(args, m):
    return os.path.join(args.models, os.path.basename(m["mmproj"]["file"])) if m.get("mmproj") else None


# ------------------------------------------------------------------------------------------------ flags
FLAG_PATTERN = r"(cpu-moe|n-cpu-moe|moe-cache|LLAMA_ARG_CPU_MOE|LLAMA_ARG_N_CPU_MOE|LLAMA_ARG_MOE|--ple\b|lazy-mode|load-mode|spec-type|spec-draft|draft-mtp|--fit|flash-attn|cache-type-k|cache-type-v|cache-reuse|cache-ram|ctx-checkpoints|--reasoning|reasoning-budget|chat-template-kwargs|--mmproj|image-max-tokens|--mlock|--no-mmap|--mmap|override-tensor|n-gpu-layers|--device|sleep-idle|--kv-unified|swa-full)"


def flags(args):
    server = find_exe(args.engine, "llama-server")
    ver = subprocess.run([server, "--version"], capture_output=True, text=True, timeout=60)
    help_ = subprocess.run([server, "--help"], capture_output=True, text=True, timeout=60)
    text = help_.stdout + help_.stderr
    lines = [l.rstrip() for l in text.splitlines() if re.search(FLAG_PATTERN, l)]
    out = {"version": (ver.stdout + ver.stderr).strip()[-600:], "lines": lines,
           "has": {k: bool(re.search(p, text)) for k, p in {
               "--cpu-moe": r"--cpu-moe", "LLAMA_ARG_CPU_MOE": r"LLAMA_ARG_CPU_MOE\b", "--n-cpu-moe": r"--n-cpu-moe",
               "--moe-cache-mib": r"--moe-cache-mib", "LLAMA_ARG_MOE_CACHE_MIB": r"LLAMA_ARG_MOE_CACHE_MIB",
               "--ple": r"--ple\b", "--lazy-mode": r"--lazy-mode", "--load-mode": r"--load-mode", "draft-mtp": r"draft-mtp",
               "--fit": r"--fit\b", "--cache-reuse": r"--cache-reuse", "--cache-ram": r"--cache-ram", "--reasoning": r"--reasoning\b",
               "--flash-attn": r"--flash-attn", "--image-max-tokens": r"--image-max-tokens", "--sleep-idle-seconds": r"--sleep-idle-seconds"}.items()}}
    print("\n".join(lines))
    emit("FLAGS", out)
    json.dump(out, open(args.out, "w", encoding="utf-8"), ensure_ascii=False, indent=1)


def supported_extra(engine_dir, m):
    """Options propres au modèle ; celles de extraSiDispo seulement si cette version de llama-server les connaît."""
    extra = list(m.get("extra", []))
    if m.get("extraSiDispo"):
        server = find_exe(engine_dir, "llama-server")
        text = subprocess.run([server, "--help"], capture_output=True, text=True, timeout=60)
        text = text.stdout + text.stderr
        for opt in m["extraSiDispo"]:
            if re.search(re.escape(opt[0]) + r"\b", text):
                extra += opt
            else:
                print(f"option absente de ce llama-server : {opt[0]}")
    return extra


# ------------------------------------------------------------------------------------------------ perf
def parse_bench(out):
    first = re.search(r"\[\s*\{", out)
    start, end = (first.start() if first else -1), out.rfind("]")
    if start < 0:
        raise ValueError("pas de tableau")
    try:
        return json.loads(out[start:end + 1])
    except Exception:
        return json.loads(out[start:].rstrip().rstrip(",") + "\n]")


def perf(args):
    res = json.load(open(args.resolved, encoding="utf-8"))
    m = model_entry(res, args.model)
    bench = find_exe(args.engine, "llama-bench")
    rows = []
    for spec in args.specs.split(";"):
        cmd = [bench, "-m", gguf_path(args, m), "-t", args.threads, "-r", "2", "-o", "json"] + spec.split()
        print(" ".join(cmd), flush=True)
        t0 = time.time()
        p = subprocess.run(cmd, capture_output=True, text=True, timeout=5400)
        print(p.stderr[-2500:])
        try:
            for r in parse_bench(p.stdout):
                rows.append({"spec": spec, "threads": r.get("n_threads"), "prompt": r.get("n_prompt"), "gen": r.get("n_gen"),
                             "depth": r.get("n_depth"), "tps": round(r.get("avg_ts", 0), 2), "stddev": round(r.get("stddev_ts", 0), 2),
                             "backend": r.get("backends"), "size": r.get("model_size"), "params": r.get("model_n_params"),
                             "type": r.get("model_type"), "build": r.get("build_number"), "seconds": round(time.time() - t0)})
        except Exception as e:
            print(f"llama-bench {spec} : pas de JSON ({e}) ; sortie : {p.stdout[-1500:]}")
    out = {"model": args.model, "runner": args.runner, "cpu": cpu_name(), "logicalCpus": os.cpu_count(), "rows": rows}
    emit("PERF", out)
    json.dump(out, open(args.out, "w"), indent=1)


def cpu_name():
    try:
        if os.name == "nt":
            return subprocess.run(["powershell", "-NoProfile", "-Command", "(Get-CimInstance Win32_Processor).Name"], capture_output=True, text=True).stdout.strip()
        return next(l.split(":", 1)[1].strip() for l in open("/proc/cpuinfo") if l.startswith("model name"))
    except Exception:
        return platform.processor()


def drop_caches():
    """Vrai démarrage à froid sous Linux : vide le cache de fichiers (runner jetable, sudo sans mot de passe)."""
    if sys.platform.startswith("linux"):
        r = subprocess.run("sync && echo 3 | sudo tee /proc/sys/vm/drop_caches >/dev/null", shell=True)
        return r.returncode == 0
    return False


def mem_available():
    try:
        import psutil
        return psutil.virtual_memory().available
    except Exception:
        return None


# ------------------------------------------------------------------------------------------------ server
class Server:
    def __init__(self, engine_dir, gguf, mmproj, threads, ctx, extra, log="server.log"):
        self.key = secrets.token_hex(16)
        s = socket.socket()
        s.bind(("127.0.0.1", 0))
        self.port = s.getsockname()[1]
        s.close()
        exe = find_exe(engine_dir, "llama-server")
        self.cmd = [exe, "-m", gguf, "--host", "127.0.0.1", "--port", str(self.port), "-c", str(ctx),
                    "-t", str(threads), "--parallel", "1", "--no-webui", "--jinja"] + (["--mmproj", mmproj] if mmproj else []) + extra
        print("serveur : " + " ".join(self.cmd), flush=True)
        env = dict(os.environ, LLAMA_API_KEY=self.key)
        self.logname = log
        self.log = open(log, "w", encoding="utf-8", errors="replace")
        t0 = time.time()
        self.proc = subprocess.Popen(self.cmd, stdout=self.log, stderr=subprocess.STDOUT, env=env)
        while True:
            if self.proc.poll() is not None:
                raise SystemExit("llama-server s'est arrêté au démarrage : " + open(log, encoding="utf-8", errors="replace").read()[-4000:])
            try:
                with urllib.request.urlopen(f"http://127.0.0.1:{self.port}/health", timeout=5) as r:
                    if r.status == 200:
                        break
            except Exception:
                pass
            if time.time() - t0 > 1800:
                raise SystemExit("llama-server ne répond pas après 30 min")
            time.sleep(0.25)
        self.load_seconds = round(time.time() - t0, 2)
        print(f"serveur prêt en {self.load_seconds} s", flush=True)

    def _ps(self):
        try:
            import psutil
            return psutil.Process(self.proc.pid)
        except Exception:
            return None

    def memory(self):
        p = self._ps()
        if not p:
            return {}
        mi = p.memory_info()
        d = {"rss": mi.rss, "vms": getattr(mi, "vms", None)}
        if hasattr(mi, "peak_wset"):
            d["peak"] = mi.peak_wset
        try:
            full = p.memory_full_info()
            d["uss"] = getattr(full, "uss", None)
        except Exception:
            pass
        return d

    def cpu_times(self):
        p = self._ps()
        if not p:
            return None
        t = p.cpu_times()
        return t.user + t.system

    def chat(self, messages, tools=None, max_tokens=256, timeout=1800, kwargs=None, response_format=None, cache_prompt=True, sampling=None):
        body = {"messages": messages, "stream": True, "max_tokens": max_tokens, "temperature": 0.3, "top_p": 0.9, "top_k": 20, "seed": 42,
                "chat_template_kwargs": kwargs or {}, "cache_prompt": cache_prompt, "stream_options": {"include_usage": True}}
        if sampling:
            body.update(sampling)
        if tools:
            body["tools"] = tools
        if response_format:
            body["response_format"] = response_format
        req = urllib.request.Request(f"http://127.0.0.1:{self.port}/v1/chat/completions", data=json.dumps(body).encode(),
                                     headers={"Content-Type": "application/json", "Authorization": f"Bearer {self.key}", **UA})
        t0 = time.time()
        c0 = self.cpu_times()
        first = first_content = None
        text, reasoning, calls, timings = "", "", {}, None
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
                    for ch in chunk.get("choices", []):
                        d = ch.get("delta") or {}
                        if (d.get("content") or d.get("tool_calls") or d.get("reasoning_content")) and first is None:
                            first = time.time() - t0
                        if (d.get("content") or d.get("tool_calls")) and first_content is None:
                            first_content = time.time() - t0
                        text += d.get("content") or ""
                        reasoning += d.get("reasoning_content") or ""
                        for tc in d.get("tool_calls") or []:
                            c = calls.setdefault(tc.get("index", 0), {"name": "", "arguments": "", "id": ""})
                            fn = tc.get("function") or {}
                            c["name"] += fn.get("name") or ""
                            c["arguments"] += fn.get("arguments") or ""
                            c["id"] += tc.get("id") or ""
        except urllib.error.HTTPError as e:
            return {"error": f"HTTP {e.code}: {e.read().decode('utf-8', 'replace')[:400]}", "seconds": round(time.time() - t0, 2)}
        except Exception as e:
            return {"error": str(e)[:400], "seconds": round(time.time() - t0, 2)}
        wall = time.time() - t0
        c1 = self.cpu_times()
        t = timings or {}
        return {"text": text, "reasoningChars": len(reasoning), "calls": list(calls.values()), "seconds": round(wall, 2),
                "firstTokenSeconds": round(first, 3) if first else None, "firstContentSeconds": round(first_content, 3) if first_content else None,
                "promptTokens": t.get("prompt_n"), "promptMs": t.get("prompt_ms"), "promptTps": t.get("prompt_per_second"),
                "genTokens": t.get("predicted_n"), "genTps": t.get("predicted_per_second"), "cachedTokens": t.get("cache_n"),
                "cpuCores": round((c1 - c0) / wall, 2) if (c0 is not None and c1 is not None and wall > 0) else None}

    def stop(self):
        self.proc.terminate()
        try:
            self.proc.wait(30)
        except Exception:
            self.proc.kill()
        self.log.close()


# ------------------------------------------------------------------------------------------------ serve (latences)
COMPACT_PROMPT = (
    "Tu es Pley, l'assistant vocal de PleyCompanion sur ce PC Windows. Réponds toujours en français, en une ou deux phrases courtes "
    "faites pour être lues à voix haute : pas de liste, pas de Markdown, pas d'emoji.\n"
    "Si la question concerne l'écran, regarde la capture. Pour montrer un élément, commence ta réponse par "
    "[POINT:x,y:nom court|texte exact affiché] où x et y sont les coordonnées en pixels du centre de l'élément dans la capture "
    "(origine en haut à gauche). Si montrer n'aide pas, commence par [POINT:none].\n"
    "Quand on te demande d'ouvrir une application, un site ou un dossier, de chercher sur le web ou un fichier, de régler le volume, "
    "de contrôler la musique ou de faire défiler, appelle l'outil correspondant au lieu d'expliquer."
)

QUESTIONS = ["Donne-moi une idée de repas rapide pour ce soir.", "Explique ce qu'est un tableur à un enfant de dix ans.",
             "Comment écrire un mail pour décaler une réunion ?", "Quelle est la différence entre un fichier PDF et un fichier Word ?",
             "Propose trois titres pour une note sur le budget 2026.", "Comment rester concentré en télétravail ?",
             "Que veut dire l'acronyme PDF ?", "Donne un conseil pour mieux dormir.", "À quoi sert la touche Échap ?",
             "Résume l'intérêt d'un gestionnaire de mots de passe."]

FILLER = ("Le service technique prépare la migration des postes de travail vers la nouvelle version du système. "
          "Chaque équipe doit vérifier ses dossiers partagés, ses raccourcis et ses applications métier avant la date prévue. ")


def random_prefix(n_words):
    return " ".join("".join(random.choice(string.ascii_lowercase) for _ in range(random.randint(3, 9))) for _ in range(n_words))


def serve(args):
    """Latences de service avec la vraie forme d'une question de PleyCompanion (prompt système + outils)."""
    res = json.load(open(args.resolved, encoding="utf-8"))
    m = model_entry(res, args.model)
    tools = json.load(open(os.path.join(HERE, "tools.json"), encoding="utf-8"))
    full_prompt = open(os.path.join(HERE, "system-prompt-fr.txt"), encoding="utf-8").read()
    kw = m.get("kwargs", {})
    extra = supported_extra(args.engine, m) + (args.extra.split() if args.extra else [])
    out = {"model": args.model, "runner": args.runner, "cpu": cpu_name(), "threads": args.threads, "ctx": args.ctx, "extra": extra,
           "weightsBytes": m["weightsBytes"], "memAvailableBefore": mem_available()}
    cold = drop_caches()
    srv = Server(args.engine, gguf_path(args, m), None, args.threads, args.ctx, extra)
    out["loadColdSeconds" if cold else "loadSeconds"] = srv.load_seconds
    out["memAfterLoad"] = srv.memory()
    # 1) Première question à froid (aucun cache de prompt) : prompt complet de l'app + 21 outils.
    sysmsg = {"role": "system", "content": full_prompt}
    r = srv.chat([sysmsg, {"role": "user", "content": QUESTIONS[0]}], tools=tools, max_tokens=64, kwargs=kw)
    out["firstQuestionFull"] = r
    print(f"1re question (prompt complet {r.get('promptTokens')} jetons) : 1er jeton {r.get('firstTokenSeconds')} s, lecture {r.get('promptTps')} j/s", flush=True)
    # 2) Questions suivantes, même préfixe (cache de prompt) : le cas normal d'une conversation.
    warm = []
    for q in QUESTIONS[1:6]:
        r = srv.chat([sysmsg, {"role": "user", "content": q}], tools=tools, max_tokens=160, kwargs=kw)
        warm.append(r)
        print(f"à chaud : 1er jeton {r.get('firstTokenSeconds')} s ({r.get('cachedTokens')} en cache), {r.get('genTps') and round(r['genTps'], 1)} j/s, CPU {r.get('cpuCores')} cœurs", flush=True)
    out["warm"] = warm
    # 3) Prompts variables SANS cache (préfixe unique) à plusieurs tailles : lecture du prompt et premier jeton.
    nocache = []
    for words in (60, 400, 1500):
        content = random_prefix(8) + "\n" + (FILLER * max(1, words // 30))[: words * 7] + "\nRésume ce texte en une phrase."
        r = srv.chat([{"role": "user", "content": content}], max_tokens=48, kwargs=kw, cache_prompt=False)
        r["words"] = words
        nocache.append(r)
        print(f"sans cache {r.get('promptTokens')} jetons : 1er jeton {r.get('firstTokenSeconds')} s, lecture {r.get('promptTps') and round(r['promptTps'], 1)} j/s", flush=True)
    out["noCache"] = nocache
    # 4) Génération longue (réponse écrite) : débit soutenu.
    r = srv.chat([{"role": "user", "content": "Écris un texte de 300 mots sur l'organisation d'une semaine de travail efficace."}],
                 max_tokens=400, kwargs=kw)
    out["longGeneration"] = r
    print(f"génération longue : {r.get('genTokens')} jetons à {r.get('genTps') and round(r['genTps'], 1)} j/s, CPU {r.get('cpuCores')} cœurs", flush=True)
    # 5) Stabilité : série prolongée de questions variées (même préfixe), mémoire relevée à chaque tour.
    series = []
    t_end = time.time() + args.soak * 60
    i = 0
    while time.time() < t_end:
        q = QUESTIONS[i % len(QUESTIONS)] + f" (question {i + 1})"
        r = srv.chat([{"role": "system", "content": COMPACT_PROMPT}, {"role": "user", "content": q}], max_tokens=96, kwargs=kw)
        series.append({"i": i, "genTps": r.get("genTps"), "firstTokenSeconds": r.get("firstTokenSeconds"), "error": r.get("error"),
                       "rss": srv.memory().get("rss")})
        i += 1
    out["soak"] = {"minutes": args.soak, "requests": len(series), "errors": sum(1 for s in series if s["error"]), "rows": series}
    if series:
        tps = [s["genTps"] for s in series if s["genTps"]]
        rss = [s["rss"] for s in series if s["rss"]]
        print(f"série de {len(series)} questions : débit {min(tps, default=0):.1f}–{max(tps, default=0):.1f} j/s, "
              f"RSS {min(rss, default=0)/2**30:.2f}–{max(rss, default=0)/2**30:.2f} Gio, erreurs {out['soak']['errors']}", flush=True)
    out["memEnd"] = srv.memory()
    out["memAvailableEnd"] = mem_available()
    srv.stop()
    # 6) Rechargement à chaud (fichiers déjà en cache) : le cas « libéré après inactivité puis rappelé ».
    srv = Server(args.engine, gguf_path(args, m), None, args.threads, args.ctx, extra, log="server-warm.log")
    out["loadWarmSeconds"] = srv.load_seconds
    srv.stop()
    emit("SERVE", out)
    json.dump(out, open(args.out, "w", encoding="utf-8"), ensure_ascii=False, indent=1)


# ------------------------------------------------------------------------------------------------ quality
def fold(s):
    s = s.lower().replace("’", "'").replace("\u00a0", " ").replace("\u202f", " ")
    for tiret in "\u2010\u2011\u2012\u2013\u2014\u2212":
        s = s.replace(tiret, "-")
    s = unicodedata.normalize("NFKD", s)
    return "".join(c for c in s if not unicodedata.combining(c))


FRENCH = {"le", "la", "les", "de", "des", "du", "un", "une", "et", "est", "en", "pour", "que", "qui", "dans", "sur", "pas", "vous", "tu", "il",
          "ce", "a", "au", "avec", "clique", "ton", "ta", "tes", "votre", "sont", "c'est", "je", "ou", "oui", "non"}
ENGLISH = {"the", "is", "and", "you", "to", "of", "it", "that", "this", "click", "your", "are", "with", "on", "for"}


def is_french(text):
    words = re.findall(r"[a-zàâçéèêëîïôûùüÿœ']+", text.lower())
    return sum(w in FRENCH for w in words) >= sum(w in ENGLISH for w in words)


POINT = re.compile(r"\[POINT:\s*(-?\d+)\s*,\s*(-?\d+)")
POINT_TEXT = re.compile(r"\[POINT:[^\]|]*\|([^\]]*)\]")


def fold_pattern(p):
    # Retire seulement les accents : passer le motif en minuscules changerait \W en \w ou \S en \s.
    p = unicodedata.normalize("NFKD", p.replace("’", "'"))
    return "".join(c for c in p if not unicodedata.combining(c))


def check_expected(text, case):
    # Les balises [POINT:…] sont retirées par l'app avant affichage et synthèse vocale.
    t = fold(re.sub(r"\[POINT:[^\]]*\]", "", text)).strip()
    ok = all(re.search(fold_pattern(p), t, re.M | re.I) for p in case.get("attendu", []))
    ok = ok and not any(re.search(fold_pattern(p), t, re.M | re.I) for p in case.get("interdit", []))
    if "maxMots" in case:
        ok = ok and len(re.findall(r"\S+", re.sub(r"\[POINT:[^\]]*\]", "", text))) <= case["maxMots"]
    return ok


def call_matches(c, name, args):
    if not re.fullmatch(name, c["name"]):
        return False
    try:
        a = json.loads(c["arguments"] or "{}")
    except Exception:
        return False
    return all(any(re.search(fold(v), fold(str(a.get(k2, "")))) for k2 in ([k] if k in a else list(a.keys()))) for k, v in args.items())


def check_tool(result, case):
    calls = result.get("calls") or []
    if case["outil"] is None:
        return not calls and check_expected(result.get("text", ""), case)
    return any(call_matches(c, case["outil"], case.get("args", {})) for c in calls)


def uia_lines(elements):
    lines = []
    for i, e in enumerate(elements, 1):
        x0, y0, x1, y1 = e["box"]
        lines.append(f"{i}. {e['role']} « {e['name'][:60]} » centre ({(x0 + x1)//2},{(y0 + y1)//2})")
    return "[Éléments de l'écran lus par l'accessibilité Windows et l'OCR, coordonnées en pixels de la capture 1280x800 :\n" + "\n".join(lines) + "]"


def point_hit(text, box, margin=6):
    mm = POINT.search(text)
    if not mm:
        return False, None
    x, y = int(mm.group(1)), int(mm.group(2))
    x0, y0, x1, y1 = box
    return (x0 - margin <= x <= x1 + margin and y0 - margin <= y <= y1 + margin), [x, y]


def validate_schema(obj, schema):
    if schema.get("type") == "object":
        if not isinstance(obj, dict):
            return False
        for k in schema.get("required", []):
            if k not in obj:
                return False
        for k, sub in schema.get("properties", {}).items():
            if k in obj and not validate_schema(obj[k], sub):
                return False
        return True
    if schema.get("type") == "string":
        return isinstance(obj, str) and ("enum" not in schema or obj in schema["enum"])
    return True


def quality(args):
    res = json.load(open(args.resolved, encoding="utf-8"))
    m = model_entry(res, args.model)
    cases = json.load(open(os.path.join(HERE, "cas.json"), encoding="utf-8"))
    plus = json.load(open(os.path.join(HERE, "cas-plus.json"), encoding="utf-8"))
    tools = json.load(open(os.path.join(HERE, "tools.json"), encoding="utf-8"))
    truth = json.load(open(os.path.join(HERE, "ecrans", "verite-terrain.json"), encoding="utf-8"))
    kw = m.get("kwargs", {})
    extra = supported_extra(args.engine, m) + (args.extra.split() if args.extra else [])
    mmproj = mmproj_path(args, m)
    if mmproj:
        extra += ["--image-max-tokens", "384"]
    srv = Server(args.engine, gguf_path(args, m), mmproj, args.threads, args.ctx, extra)
    out = {"model": args.model, "runner": args.runner, "cpu": cpu_name(), "threads": args.threads, "loadSeconds": srv.load_seconds,
           "parts": m["parts"], "license": m.get("license"), "cases": []}

    def record(section, case_id, mode, result, ok, more=None):
        row = {"section": section, "id": case_id, "mode": mode, "ok": bool(ok), **{k: v for k, v in result.items() if k != "text"},
               "text": (result.get("text") or "")[:400]}
        if more:
            row.update(more)
        out["cases"].append(row)
        print(f"[{section}/{mode}] {case_id}: {'OK ' if ok else 'NON'} {result.get('seconds')} s (1er jeton {result.get('firstTokenSeconds')} s) "
              f"{result.get('error') or ''} → {(result.get('text') or '')[:180]!r} {result.get('calls') or ''}", flush=True)

    def ask(q, **k):
        return srv.chat([{"role": "system", "content": COMPACT_PROMPT}, {"role": "user", "content": q}], kwargs=kw, **k)

    # Préparation : le prompt système et les outils sont lus une fois (comme PleyCompanion le fait pendant que l'on parle).
    r = srv.chat([{"role": "system", "content": COMPACT_PROMPT}, {"role": "user", "content": "Bonjour"}], tools=tools, max_tokens=1, kwargs=kw)
    record("prechauffage", "systeme+outils", "compact", r, "error" not in r)
    for c in cases["texte"]:
        r = ask(c["question"], max_tokens=220)
        record("texte", c["id"], "compact", r, "error" not in r and check_expected(r["text"], c) and is_french(r["text"]))
    for sec in ("redaction", "consignes", "raisonnement", "conversation"):
        for c in plus[sec]:
            r = ask(c["question"], max_tokens=260)
            record(sec, c["id"], "compact", r, "error" not in r and check_expected(r["text"], c) and is_french(r["text"]))
    for c in plus["json"]:
        rf = {"type": "json_schema", "json_schema": {"name": c["id"].replace("-", "_"), "schema": c["schema"], "strict": True}}
        r = srv.chat([{"role": "system", "content": "Tu extrais des informations et réponds uniquement en JSON."}, {"role": "user", "content": c["question"]}],
                     max_tokens=200, kwargs=kw, response_format=rf)
        ok = False
        try:
            obj = json.loads(r.get("text") or "")
            ok = validate_schema(obj, c["schema"]) and all(re.search(fold(v), fold(str(obj.get(k, "")))) for k, v in c["verifier"].items())
        except Exception:
            pass
        record("json", c["id"], "schema", r, ok)
    for c in cases["outils"] + plus["outils"]:
        r = srv.chat([{"role": "system", "content": COMPACT_PROMPT}, {"role": "user", "content": c["question"]}], tools=tools, max_tokens=200, kwargs=kw)
        record("outils", c["id"], "compact", r, "error" not in r and check_tool(r, c))
    for c in plus["enchainements"]:
        msgs = [{"role": "system", "content": COMPACT_PROMPT}, {"role": "user", "content": c["question"]}]
        ok_steps = 0
        total_s = 0.0
        last = {}
        for n, step in enumerate(c["etapes"]):
            r = srv.chat(msgs, tools=tools, max_tokens=200, kwargs=kw)
            total_s += r.get("seconds") or 0
            last = r
            hit = next((cl for cl in r.get("calls") or [] if call_matches(cl, step["outil"], step.get("args", {}))), None)
            if not hit:
                break
            ok_steps += 1
            if "resultat" in step:
                cid = hit.get("id") or f"call_{n}"
                msgs.append({"role": "assistant", "content": r.get("text") or "", "tool_calls": [{"id": cid, "type": "function", "function": {"name": hit["name"], "arguments": hit["arguments"]}}]})
                msgs.append({"role": "tool", "tool_call_id": cid, "content": step["resultat"]})
        record("enchainements", c["id"], "simule", {**last, "seconds": round(total_s, 2)}, ok_steps == len(c["etapes"]), {"steps": ok_steps, "of": len(c["etapes"])})
    if m.get("vision"):
        for c in cases["vision"]:
            elements = truth[c["ecran"]]
            b64 = base64.b64encode(open(os.path.join(HERE, "ecrans", c["ecran"] + ".png"), "rb").read()).decode()
            content = [{"type": "text", "text": "capture de l'écran principal, focus principal (image dimensions: 1280x800 pixels)"},
                       {"type": "image_url", "image_url": {"url": "data:image/png;base64," + b64}},
                       {"type": "text", "text": c["question"] + "\n\n" + uia_lines(elements)}]
            r = srv.chat([{"role": "system", "content": COMPACT_PROMPT}, {"role": "user", "content": content}], max_tokens=160, kwargs=kw)
            if "cible" in c:
                box = next(e["box"] for e in elements if e["id"] == c["cible"])
                ok, pt = point_hit(r.get("text", ""), box)
                target = next(e["name"] for e in elements if e["id"] == c["cible"])
                tm = POINT_TEXT.search(r.get("text", ""))
                text_ok = bool(tm) and len(fold(tm.group(1).strip())) >= 3 and (fold(tm.group(1).strip()) in fold(target) or fold(target) in fold(tm.group(1).strip()))
                record("vision", c["id"], "app", r, ok and "error" not in r, {"point": pt, "box": box, "textOk": text_ok, "okWithSnap": (ok or text_ok) and "error" not in r})
            else:
                record("vision", c["id"], "app", r, "error" not in r and check_expected(r.get("text", ""), c))
    out["memEnd"] = srv.memory()
    srv.stop()
    summary = {}
    for row in out["cases"]:
        s = summary.setdefault(row["section"], {"ok": 0, "n": 0, "seconds": 0.0})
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
        print(f"RÉSUMÉ {args.model} {k}: {s['ok']}/{s['n']}" + (f" (avec recalage : {s['okWithSnap']}/{s['n']})" if "okWithSnap" in s else "") + f" en {s['meanSeconds']} s par cas")


def main():
    p = argparse.ArgumentParser()
    sub = p.add_subparsers(dest="cmd", required=True)
    a = sub.add_parser("resolve"); a.add_argument("--out", default="resolved.json"); a.add_argument("--only", default="")
    a = sub.add_parser("engine"); a.add_argument("--resolved", default="resolved.json"); a.add_argument("--asset", required=True); a.add_argument("--dir", required=True)
    a = sub.add_parser("model"); a.add_argument("--resolved", default="resolved.json"); a.add_argument("--model", required=True); a.add_argument("--dir", required=True)
    a = sub.add_parser("flags"); a.add_argument("--engine", required=True); a.add_argument("--out", default="flags.json")
    for name in ("perf", "serve", "quality"):
        a = sub.add_parser(name)
        a.add_argument("--resolved", default="resolved.json"); a.add_argument("--model", required=True)
        a.add_argument("--engine", required=True); a.add_argument("--models", required=True)
        a.add_argument("--runner", default=os.environ.get("RUNNER_LABEL", platform.platform()))
        a.add_argument("--threads", default="4"); a.add_argument("--out", default=f"{name}.json")
        a.add_argument("--ctx", type=int, default=16384); a.add_argument("--extra", default="")
        a.add_argument("--specs", default="-p 512 -n 128;-p 0 -n 128 -d 4096")
        a.add_argument("--soak", type=float, default=10.0)
    args = p.parse_args()
    {"resolve": resolve, "engine": engine, "model": model, "flags": flags, "perf": perf, "serve": serve, "quality": quality}[args.cmd](args)


if __name__ == "__main__":
    main()
