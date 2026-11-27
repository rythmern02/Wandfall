"""Render the local Kokoro narration and FFmpeg-processed in-game spell voices."""
import argparse
import json
import subprocess
from pathlib import Path

import soundfile as sf
from kokoro_onnx import Kokoro

ROOT = Path(__file__).resolve().parents[2]
SPELLS = {
    "Torpora": ("tˈɔɹpəɹə", 1.14, "83|142", "0.25|0.12"),
    "MortisVerbum": ("mˈɔɹtɪs vˈɛɹbəm", 1.08, "102|192", "0.28|0.17"),
    "LuxHasta": ("lˈʊks hˈastə", 1.12, "69|132", "0.23|0.14"),
    "CustosLucis": ("kˈʊstɔs lˈʊkɪs", 0.98, "122|244", "0.32|0.19"),
}

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("model_dir", type=Path, help="Directory containing Kokoro v1 model and voice weights")
parser.add_argument("output", type=Path)
parser.add_argument("--spells", action="store_true")
parser.add_argument("--narration", action="store_true")
args = parser.parse_args()
args.output.mkdir(parents=True, exist_ok=True)
voice = Kokoro(str(args.model_dir / "kokoro-v1.0.onnx"), str(args.model_dir / "voices-v1.0.bin"))

def read(text, character, speed, phonemes=False):
    return voice.create(text, voice=character, speed=speed, lang="en-us", is_phonemes=phonemes)

def render_spell(name, phonemes, speed, delay, decay):
    samples, rate = read(phonemes, "am_adam", speed, phonemes=True)
    source = args.output / f"{name}-dry.wav"
    sf.write(source, samples, rate)
    output = ROOT / "client/Assets/DeadDrop/Data/Spells/Voice" / f"{name}.wav"
    subprocess.run([
        "ffmpeg", "-nostdin", "-hide_banner", "-loglevel", "error", "-y", "-i", str(source),
        "-af", f"highpass=f=80,lowpass=f=7200,acompressor=threshold=0.13:ratio=2.6:attack=4:release=85:makeup=1.6,aecho=0.86:0.82:{delay}:{decay},alimiter=limit=0.79",
        "-ar", "44100", "-ac", "1", "-c:a", "pcm_s16le", str(output),
    ], check=True)

if args.spells:
    for name, settings in SPELLS.items():
        render_spell(name, *settings)
if args.narration:
    script = json.loads(Path(__file__).with_name("script.json").read_text())
    for cue in script:
        for index, beat in enumerate(cue["beats"]):
            speed = .99 if cue["shot"] in ("duel", "caught") else .96
            samples, rate = read(beat["line"], "af_bella", speed)
            if beat["at"] + len(samples) / rate > cue["seconds"]:
                raise ValueError(f"Narration runs past the end of {cue['shot']}")
            sf.write(args.output / f"{cue['shot']}-{index}.wav", samples, rate)
            print(f"{cue['shot']}-{index}: {len(samples) / rate:.2f}s", flush=True)
