#!/usr/bin/env python3
# Recherche Pley Local : le LLM local tourne-t-il encore bien quand la voix travaille en même temps ?
# Sur un runner Windows x64 sans GPU (4 vCPU, 16 Go), mesure seul puis en parallèle :
#   - LLM : llama-server (bench.Server), réponse de 256 jetons ;
#   - TTS : Pocket TTS, binaire Windows officiel et voix Estelle, exactement les fichiers épinglés par PleyCompanion ;
#   - STT : Parakeet V3 int8 par sherpa-onnx (le moteur de Parakeet dans PleyCompanion), sur un audio produit par Estelle.
# Voxtral Realtime (transcribe.cpp) n'a pas d'exécutable autonome publié : voir l'étape « transcribe.cpp » du workflow.
import argparse, json, os, subprocess, sys, threading, time, wave

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "pley-local", "banc"))
import bench  # noqa: E402

SENTENCES = [
    "Bonjour, je suis Pley. Je peux t'aider à retrouver un fichier, à écrire un mail ou à comprendre ce qui est affiché à l'écran.",
    "La réunion de lundi est décalée à mardi dix heures, dans la salle du deuxième étage.",
    "Pour créer un nouveau dossier, clique sur le bouton Nouveau en haut à gauche de l'explorateur.",
]


def wav_seconds(path):
    with wave.open(path) as w:
        return w.getnframes() / w.getframerate()


class Tts:
    def __init__(self, folder):
        self.folder = folder
        self.exe = os.path.join(folder, "pocket-tts.exe")

    def say(self, text, out):
        out = os.path.abspath(out)
        t0 = time.time()
        p = subprocess.run([self.exe, "generate", "--config", "french.yaml", "--voice", "estelle.safetensors", "--text", "-", "--output-path", out],
                           input=text, text=True, capture_output=True, cwd=self.folder, timeout=600)
        dt = time.time() - t0
        if p.returncode != 0 or not os.path.exists(out):
            raise RuntimeError(f"pocket-tts : {p.returncode} {p.stderr[-800:]}")
        audio = wav_seconds(out)
        return {"seconds": round(dt, 2), "audioSeconds": round(audio, 2), "rtf": round(dt / audio, 3)}


class Stt:
    def __init__(self, folder, threads):
        import sherpa_onnx
        f = lambda pat: next(os.path.join(folder, n) for n in os.listdir(folder) if pat in n)
        self.rec = sherpa_onnx.OfflineRecognizer.from_transducer(
            encoder=f("encoder"), decoder=f("decoder"), joiner=f("joiner"), tokens=f("tokens.txt"),
            num_threads=threads, model_type="nemo_transducer", decoding_method="greedy_search")

    def transcribe(self, path):
        import numpy as np
        with wave.open(path) as w:
            sr, n, ch, width = w.getframerate(), w.getnframes(), w.getnchannels(), w.getsampwidth()
            raw = w.readframes(n)
        data = np.frombuffer(raw, dtype=np.int16 if width == 2 else np.int32).astype(np.float32)
        data = data / (32768.0 if width == 2 else 2147483648.0)
        if ch > 1:
            data = data.reshape(-1, ch).mean(axis=1)
        t0 = time.time()
        s = self.rec.create_stream()
        s.accept_waveform(sr, data)
        self.rec.decode_stream(s)
        dt = time.time() - t0
        return {"seconds": round(dt, 2), "audioSeconds": round(n / sr, 2), "rtf": round(dt / (n / sr), 3), "text": s.result.text[:200]}


def loop(fn, stop, results):
    while not stop.is_set():
        try:
            results.append(fn())
        except Exception as e:
            results.append({"error": str(e)[:300]})


def llm_answer(srv, kw):
    return srv.chat([{"role": "user", "content": "Explique en 200 mots comment organiser une semaine de travail efficace."}],
                    max_tokens=256, kwargs=kw)


def main():
    p = argparse.ArgumentParser()
    p.add_argument("--resolved", default="resolved.json"); p.add_argument("--model", required=True)
    p.add_argument("--engine", required=True); p.add_argument("--models", required=True)
    p.add_argument("--pocket", required=True); p.add_argument("--parakeet", required=True)
    p.add_argument("--out", default="concurrence.json")
    a = p.parse_args()
    res = json.load(open(a.resolved, encoding="utf-8"))
    m = bench.model_entry(res, a.model)
    kw = m.get("kwargs", {})
    out = {"model": a.model, "cpu": bench.cpu_name(), "logicalCpus": os.cpu_count(), "scenarios": {}}
    tts = Tts(a.pocket)
    os.makedirs("audio", exist_ok=True)
    # TTS seul (et production de l'audio de test pour le STT).
    tts_alone = [tts.say(s, f"audio/phrase{i}.wav") for i, s in enumerate(SENTENCES)]
    out["scenarios"]["tts-seul"] = tts_alone
    print("TTS seul :", tts_alone, flush=True)
    stt = Stt(a.parakeet, threads=2)
    stt_alone = [stt.transcribe(f"audio/phrase{i}.wav") for i in range(len(SENTENCES))]
    out["scenarios"]["stt-seul"] = stt_alone
    print("STT seul :", stt_alone, flush=True)
    extra = bench.supported_extra(a.engine, m)
    for threads in ("4", "2"):
        srv = bench.Server(a.engine, os.path.join(a.models, os.path.basename(m["parts"][0]["file"])), None, threads, 8192, extra,
                           log=f"server-t{threads}.log")
        llm_answer(srv, kw)  # préchauffage
        alone = [llm_answer(srv, kw) for _ in range(2)]
        out["scenarios"][f"llm-seul-t{threads}"] = alone
        print(f"LLM seul t{threads} :", [(r.get('genTps'), r.get('firstTokenSeconds')) for r in alone], flush=True)
        for name, jobs in (("llm+tts", ["tts"]), ("llm+stt", ["stt"]), ("llm+tts+stt", ["tts", "stt"])):
            stop = threading.Event()
            bg = {}
            threads_ = []
            if "tts" in jobs:
                bg["tts"] = []
                k = [0]
                def say(k=k):
                    k[0] += 1
                    return tts.say(SENTENCES[k[0] % len(SENTENCES)], f"audio/bg{k[0] % 4}.wav")
                threads_.append(threading.Thread(target=loop, args=(say, stop, bg["tts"])))
            if "stt" in jobs:
                bg["stt"] = []
                j = [0]
                def hear(j=j):
                    j[0] += 1
                    return stt.transcribe(f"audio/phrase{j[0] % len(SENTENCES)}.wav")
                threads_.append(threading.Thread(target=loop, args=(hear, stop, bg["stt"])))
            for t in threads_:
                t.start()
            time.sleep(2)
            runs = [llm_answer(srv, kw) for _ in range(2)]
            stop.set()
            for t in threads_:
                t.join()
            out["scenarios"][f"{name}-t{threads}"] = {"llm": runs, **bg}
            print(f"{name} t{threads} : LLM {[(r.get('genTps'), r.get('firstTokenSeconds')) for r in runs]} ; "
                  + " ; ".join(f"{k} rtf {[x.get('rtf') for x in v]}" for k, v in bg.items()), flush=True)
        out[f"memory-t{threads}"] = srv.memory()
        srv.stop()
    bench.emit("CONCURRENCE", out)
    json.dump(out, open(a.out, "w", encoding="utf-8"), ensure_ascii=False, indent=1)


if __name__ == "__main__":
    main()
