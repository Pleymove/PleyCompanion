#!/usr/bin/env python3
# Épingle les fichiers du kit de mesure Pley Local (PC avec carte graphique) : révision Hugging Face, taille, SHA-256,
# et paquets Windows de llama.cpp avec leur empreinte. Imprime « PLEY_KIT_PINS {...} » dans le journal.
import json, os, re, sys, urllib.request

UA = {"User-Agent": "pley-local-kit-pins"}
TAG = sys.argv[1] if len(sys.argv) > 1 else "b13146"

def get(url, token=None):
    h = dict(UA)
    if token:
        h["Authorization"] = f"Bearer {token}"
    with urllib.request.urlopen(urllib.request.Request(url, headers=h), timeout=60) as r:
        return json.load(r)

MODELS = [
    ("qwen4-35b-a3b", "unsloth/Qwen4-35B-A3B-GGUF", {
        "q4km": r"^UD-Q4_K_M/.*-00001-of-\d+\.gguf$", "iq4xs": r"^UD-IQ4_XS/.*-00001-of-\d+\.gguf$",
        "q3kxl": r"^UD-Q3_K_XL/.*-00001-of-\d+\.gguf$", "iq2xxs": r"^UD-IQ2_XXS/.*-00001-of-\d+\.gguf$", "engram": r"(?i)engram.*iq4_nl.*\.gguf$", "q4km_part2": r"^UD-Q4_K_M/.*-00002-of-\d+\.gguf$", "iq2xxs_part2": r"^UD-IQ2_XXS/.*-00002-of-\d+\.gguf$", "mmproj": r"^mmproj-F16\.gguf$"}),
    ("qwen3.6-35b-a3b", "unsloth/Qwen3.6-35B-A3B-GGUF", {"q4km": r"UD-Q4_K_M.*\.gguf$", "mmproj": r"^mmproj-F16\.gguf$"}),
    ("gemma-4-26b-a4b", "unsloth/gemma-4-26B-A4B-it-GGUF", {"q4km": r"^gemma-4-26B-A4B-it-UD-Q4_K_M\.gguf$|^gemma-4-26B-A4B-it-Q4_K_M\.gguf$", "mmproj": r"^mmproj-F16\.gguf$"}),
    ("gpt-oss-20b", "ggml-org/gpt-oss-20b-GGUF", {"mxfp4": r"(?i)^gpt-oss-20b-mxfp4\.gguf$"}),
    ("qwen3.5-9b", "unsloth/Qwen3.5-9B-GGUF", {"q4km": r"^Qwen3.5-9B-Q4_K_M\.gguf$", "mmproj": r"^mmproj-F16\.gguf$"}),
    ("qwen3.5-4b", "ggml-org/Qwen3.5-4B-GGUF", {"q4km": r"Q4_K_M\.gguf$", "mmproj": r"mmproj.*\.gguf$"}),
]

out = {"llamaCpp": {}, "models": {}}
rel = get(f"https://api.github.com/repos/ggml-org/llama.cpp/releases/tags/{TAG}", os.environ.get("GITHUB_TOKEN"))
out["llamaCpp"] = {"tag": TAG, "published": rel.get("published_at"), "assets": [
    {"name": a["name"], "size": a["size"], "sha256": (a.get("digest") or "").removeprefix("sha256:"), "url": a["browser_download_url"]}
    for a in rel["assets"] if re.search(r"win-(cpu-x64|cpu-arm64|vulkan-x64|cuda-[\d.]+-x64)|cudart-llama-bin-win-cuda-[\d.]+-x64", a["name"])]}
for mid, repo, pats in MODELS:
    try:
        info = get(f"https://huggingface.co/api/models/{repo}")
        tree = get(f"https://huggingface.co/api/models/{repo}/tree/{info['sha']}?recursive=true")
    except Exception as e:
        print(f"{mid}: {repo} indisponible {e}")
        continue
    files = [f for f in tree if f.get("type") == "file" and f["path"].endswith(".gguf")]
    entry = {"repo": repo, "revision": info["sha"], "license": (info.get("cardData") or {}).get("license"), "files": {}}
    for key, pat in pats.items():
        hits = sorted([f for f in files if re.search(pat, f["path"])], key=lambda f: f["size"])
        if hits:
            f = hits[0]
            entry["files"][key] = {"path": f["path"], "size": f["size"], "sha256": (f.get("lfs") or {}).get("oid")}
            print(f"{mid} {key}: {f['path']} {f['size']/1e9:.2f} Go")
        else:
            print(f"{mid} {key}: rien pour {pat} ; fichiers {[x['path'] for x in files if 'UD-Q4_K_M' in x['path'] or 'ngram' in x['path'].lower()]}")
    out["models"][mid] = entry
print("PLEY_KIT_PINS " + json.dumps(out, separators=(",", ":")))
