"""Assemble the WandFall walkthrough from Playwright footage and labeled playtest stills."""
import argparse
import json
import math
from pathlib import Path
import subprocess
import textwrap
import wave

import numpy as np
from PIL import Image, ImageDraw, ImageEnhance, ImageFont, ImageOps

ROOT = Path(__file__).resolve().parents[2]
BUILDS = ROOT / "client/Builds"
FONT = ROOT / "client/Assets/DeadDrop/Resources/Cinzel.ttf"
SANS = Path("/System/Library/Fonts/Supplemental/Arial.ttf")
WIDTH, HEIGHT, FPS, RATE = 1280, 720, 30, 24000
GOLD = (237, 198, 123)
WHITE = (240, 243, 255)
VOICE_DELAY = {"torpora": 2.8, "mortis": 2.7, "ward": 3.75}
CHAPTERS = {
    "intro": ("A WIZARD EXTRACTION GAME", "Take the relic. Make it back."),
    "lobby": ("01   ENTER THE GROVE", "WandFall / Playable WebGL build"),
    "torpora": ("02   SPELL PRACTICE", "TORPORA   /   QUICK CAST"),
    "mortis": ("03   SPELL PRACTICE", "MORTIS VERBUM   /   CLOSE RANGE"),
    "ward": ("04   SPELL PRACTICE", "CUSTOS LUCIS   /   PRACTICE GUARDIAN"),
    "loot": ("05   RAID PLAYTEST STILL", "RELIC OPENED"),
    "collector": ("06   CONTROLLED REPLAY STILL", "COLLECTOR LOCK-ON"),
    "extract": ("07   RAID PLAYTEST STILL", "EXTRACTION CONFIRMED"),
    "watch": ("08   LIVE DEVNET", "RAID #24  /  SCRIPTED PLAYTEST"),
    "tech": ("09   UNDER THE HOOD", "THE PRIVATE RAID"),
    "proof": ("10   DEVNET PLAYTEST", "FROM RELIC TO SETTLEMENT"),
    "outro": ("WIZARD EXTRACTION ON SOLANA", "Practice Spells  ·  Unity WebGL"),
}

def ffmpeg(*options):
    subprocess.run(["ffmpeg", "-nostdin", "-hide_banner", "-loglevel", "error", "-y", *map(str, options)], check=True)

def font(size, display=False):
    return ImageFont.truetype(str(FONT if display else SANS), size)

def fill_to_frame(path):
    return ImageOps.fit(Image.open(path).convert("RGB"), (WIDTH, HEIGHT), Image.Resampling.LANCZOS)

def text_center(draw, x, y, string, size, color=WHITE, display=False):
    draw.text((x, y), string, font=font(size, display), fill=color, anchor="mm")

def caption_lines(text, width):
    lines = textwrap.wrap(text, width=width, break_long_words=False)
    if len(lines) > 1 and len(lines[-1]) < width / 3:
        words = lines[-2].split()
        while len(lines[-1]) < width / 3 and len(words) > 2:
            lines[-1] = words.pop() + " " + lines[-1]
        lines[-2] = " ".join(words)
    return lines

def scenic_card(shot, capture, output):
    sources = {
        "intro": capture / "practice.png",
        "loot": BUILDS / "Moonroot-Relic.png",
        "collector": BUILDS / "Moonroot-Collector.png",
        "extract": BUILDS / "Moonroot-Extracted.png",
        "tech": capture / "practice.png",
        "proof": BUILDS / "Moonroot-Extracted.png",
        "outro": capture / "lobby.png",
    }
    photo = fill_to_frame(sources[shot])
    if shot in ("loot", "collector", "extract"):
        photo = ImageEnhance.Brightness(photo).enhance(.94)
    elif shot in ("tech", "proof"):
        photo = Image.blend(photo, Image.new("RGB", photo.size, (8, 15, 35)), .87)
        d = ImageDraw.Draw(photo)
        text_center(d, 640, 153, CHAPTERS[shot][1], 44, display=True)
        if shot == "tech":
            boxes = [
                ("SOLANA DEVNET", "Wallet approval", "Vault & settlement"),
                ("PRIVATE ROLLUP", "Casts, movement & storm", "Private bags & Collector"),
                ("PUBLIC VIEW", "Live player state", "Spectators"),
            ]
        else:
            boxes = [
                ("RELICS", "Public VRF", "Private crate shuffle"),
                ("RAID #14", "Two Unity clients", "Relic extracted"),
                ("PAYOUT", "3.699226 test tokens", "Confirmed on devnet"),
            ]
        for index, (name, first, second) in enumerate(boxes):
            x = 63 + index * 395
            d.rounded_rectangle((x, 235, x + 363, 460), radius=16, fill=(15, 26, 49), outline=GOLD, width=2)
            text_center(d, x + 181, 292, name, 23, GOLD, True)
            text_center(d, x + 181, 362, first, 25)
            text_center(d, x + 181, 403, second, 22, (186, 202, 232))
        text_center(d, 640, 522,
                    "One approval per raid • Session-signed actions" if shot == "tech"
                    else "Recorded test result • Evidence in the repository", 24, GOLD)
    else:
        photo = Image.blend(photo, Image.new("RGB", photo.size, (8, 14, 32)), .64)
        d = ImageDraw.Draw(photo)
        logo = Image.open(ROOT / "docs/img/wandfall-logo.png").convert("RGBA")
        logo.thumbnail((910, 202), Image.Resampling.LANCZOS)
        photo.paste(logo, ((WIDTH-logo.width)//2, 174), logo)
        text_center(d, 640, 408, CHAPTERS[shot][1], 32, WHITE, True)
    photo.save(output)

def overlay(caption, shot, output):
    image = Image.new("RGBA", (WIDTH, HEIGHT))
    d = ImageDraw.Draw(image)
    label, name = CHAPTERS[shot]
    if not caption and shot not in ("intro", "outro", "tech", "proof"):
        d.rounded_rectangle((WIDTH-428, 36, WIDTH-36, 115), radius=9, fill=(8, 13, 29, 222),
                            outline=(103, 124, 173, 180), width=1)
        d.line((WIDTH-407, 50, WIDTH-367, 50), fill=GOLD, width=2)
        d.text((WIDTH-405, 62), label, font=font(15), fill=GOLD)
        d.text((WIDTH-405, 85), name, font=font(16), fill=WHITE)
    if caption:
        lines = caption_lines(caption, 63)
        top = 638 - 34*(len(lines)-1)
        d.rounded_rectangle((145, top-12, WIDTH-145, top+34*len(lines)+7), radius=12, fill=(5, 9, 21, 224))
        for i, line in enumerate(lines):
            text_center(d, WIDTH//2, top+15+34*i, line, 28)
    image.save(output)

def read_mono(path):
    with wave.open(str(path)) as source:
        frames = np.frombuffer(source.readframes(source.getnframes()), dtype="<i2").astype(np.float32) / 32768
        samples = frames.reshape(-1, source.getnchannels()).mean(axis=1)
        frequency = source.getframerate()
    if frequency != RATE:
        samples = np.interp(np.arange(round(len(samples) * RATE/frequency))*frequency/RATE,
                            np.arange(len(samples)), samples)
    return samples.astype(np.float32)

def captions(text, duration):
    words = text.split()
    parts = [words[i:i+9] for i in range(0, len(words), 9)]
    if len(parts) > 1 and len(parts[-1]) < 3:
        parts[-2].extend(parts.pop())
    weight = [sum(map(len, part)) + 2*len(part) for part in parts]
    cursor = 0.0
    for part, count in zip(parts, weight):
        end = cursor + duration*count/sum(weight)
        yield cursor, end, " ".join(part)
        cursor = end

def put_audio(dst, samples, at, gain):
    start = round(at*RATE)
    if start >= len(dst):
        return
    samples = samples[:len(dst)-start]
    dst[start:start+len(samples)] += samples[:, None] * gain

def score(length):
    """Original D-minor ambient score. Chorus, bells, low strings, and a restrained pulse."""
    result = np.zeros((round(length*RATE), 2), dtype=np.float32)
    chords = [(38, 57, 62, 65), (34, 53, 58, 62), (41, 57, 60, 65), (36, 55, 60, 64)]
    def tone(note, at, seconds, gain, decay=False, pan=0):
        t = np.arange(round(seconds*RATE), dtype=np.float32)/RATE
        frequency = 440 * 2**((note-69)/12)
        if decay:
            env = np.minimum(t/.015, 1) * np.exp(-t*2.3)
        else:
            env = np.minimum(np.minimum(t/.85, (seconds-t)/1.28), 1)
        signal = np.sin(2*np.pi*frequency*t) + .17*np.sin(4*np.pi*frequency*t)
        signal += .11*np.sin(2*np.pi*frequency*1.004*t + .8)
        put_audio(result, signal*env, at, np.array([gain*(1-pan), gain*(1+pan)]))
    for bar in range(math.ceil(length/4)):
        at = bar*4
        chord = chords[bar % len(chords)]
        envelope = .75 + .25*math.sin(bar*.25)**2
        for i, note in enumerate(chord):
            tone(note, at, 4.8, envelope*(.048 if i==0 else .013), pan=(i-1.5)*.14)
        for beat in (0.14, 1.62, 2.56):
            tone(chord[2+int(beat>2)]+12, at+beat, 1.9, envelope*.026, True, pan=.28)
        if bar>4:
            for beat in (0, 2):
                tone(chord[0]-12, at+beat, .95, .046, True)
    fade = np.clip(np.minimum(np.arange(len(result))/(RATE*1.3),
                              (len(result)-np.arange(len(result)))/(RATE*2.0)), 0, 1)
    return result*fade[:, None]

def srt_time(value):
    millis = round(value*1000)
    sec, ms = divmod(millis, 1000)
    minutes, sec = divmod(sec,60)
    hour, minutes = divmod(minutes,60)
    return f"{hour:02}:{minutes:02}:{sec:02},{ms:03}"

def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("capture", type=Path)
    parser.add_argument("audio", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("--watch", type=Path, required=True, help="Live spectator footage for devnet raid #24")
    parser.add_argument("--watch-start", type=float, default=0)
    opts = parser.parse_args()
    capture, audio, output = (p.resolve() for p in (opts.capture, opts.audio, opts.output))
    output.mkdir(parents=True, exist_ok=True)
    clips = output / "segments"
    clips.mkdir(exist_ok=True)
    script = json.loads(Path(__file__).with_name("script.json").read_text())
    marks = json.loads((capture/"marks.json").read_text())
    total = sum(c["seconds"] for c in script)
    mix = score(total)
    list_file, srt, at = [], [], 0
    for cue in script:
        shot, seconds = cue["shot"], cue["seconds"]
        offset = VOICE_DELAY.get(shot, .72)
        voice = read_mono(audio/f"{shot}.wav")
        time = min(len(voice)/RATE, seconds-offset-.25)
        if time < len(voice)/RATE-.1:
            sped = clips/f"{shot}-speed.wav"
            ffmpeg("-i", audio/f"{shot}.wav", "-af", f"atempo={len(voice)/(RATE*time):.4f}", sped)
            voice = read_mono(sped)
        # Duck the score under the narration, with a short ramp at each end.
        voice_start, voice_end = round((at+offset)*RATE), round((at+offset)*RATE)+len(voice)
        duck = min(voice_end, len(mix)) - voice_start
        amount = np.minimum(np.minimum(np.arange(duck)/(RATE*.12),(duck-np.arange(duck))/(RATE*.18)),1)
        mix[voice_start:voice_start+duck] *= (1-.56*amount)[:, None]
        put_audio(mix, voice, at+offset, .81)
        raw_take = shot in ("lobby", "torpora", "mortis", "ward", "watch")
        if raw_take:
            start = opts.watch_start if shot == "watch" else marks[shot][0]
            source = opts.watch.resolve() if shot == "watch" else capture/"practice.webm"
            inputs = ["-ss", f"{start:.3f}", "-i", source]
        else:
            still = clips / f"{shot}-source.png"
            scenic_card(shot, capture, still)
            inputs = ["-i", still]
        if shot in ("torpora", "mortis", "ward"):
            raw, name, cast = {
                "torpora": ("Spark", "Torpora", "spark"),
                "mortis": ("Scatter", "MortisVerbum", "scatter"),
                "ward": ("Ward", "CustosLucis", "guardian"),
            }[shot]
            data = ROOT/"client/Assets/DeadDrop/Data/Spells"
            for trigger in marks.get(cast, []):
                dt = trigger-start
                if 0<=dt<seconds:
                    put_audio(mix, read_mono(data/f"{raw}.wav"), at+dt, .30)
                    put_audio(mix, read_mono(data/"Voice"/f"{name}.wav"), at+dt, .39)
        base = (f"[0:v]crop={WIDTH}:630:0:0,pad={WIDTH}:{HEIGHT}:0:45:0x080c19,setsar=1,fps={FPS},setpts=PTS-STARTPTS[v0]" if raw_take
                else f"[0:v]scale=1920:1080,zoompan=z='1.0+0.035*on/{seconds*FPS}':x='iw/2-iw/zoom/2':y='ih/2-ih/zoom/2':d={seconds*FPS}:s={WIDTH}x{HEIGHT}:fps={FPS}[v0]")
        filters = [base]
        layers = [(0, seconds, "")] + [(lo+offset, hi+offset, line) for lo, hi, line in captions(cue["voice"], len(voice)/RATE)]
        for i, (lo, hi, line) in enumerate(layers):
            still = clips/f"{shot}-layer-{i}.png"
            overlay(line, shot, still)
            inputs.extend(["-i", still])
            filters.append(f"[v{i}][{i+1}:v]overlay=enable='between(t,{lo:.3f},{hi:.3f})'[v{i+1}]")
            if line:
                srt.append(f"{len(srt)+1}\n{srt_time(at+lo)} --> {srt_time(at+hi)}\n" +
                           "\n".join(caption_lines(line, 46)))
        filters.append(f"[v{len(layers)}]fade=in:st=0:d=0.22,fade=out:st={seconds-.33}:d=0.33,format=yuv420p[v]")
        segment = clips/f"{shot}.mp4"
        ffmpeg(*inputs, "-filter_complex_threads", 2, "-filter_complex", ";".join(filters),
               "-map", "[v]", "-t", seconds, "-an", "-c:v", "libx264", "-preset", "veryfast", "-crf", 18, segment)
        list_file.append(f"file '{segment.name}'")
        at += seconds
        print(f"Rendered {shot} at {at}s", flush=True)
    concat = clips/"concat.txt"
    concat.write_text("\n".join(list_file)+"\n")
    subtitle = output/"WandFall-Demo.srt"
    subtitle.write_text("\n\n".join(srt)+"\n")
    wavefile = clips/"mix.wav"
    with wave.open(str(wavefile), "wb") as target:
        target.setparams((2, 2, RATE, 0, "NONE", "not compressed"))
        target.writeframes((np.clip(mix, -.95,.95)*32767).astype("<i2").tobytes())
    ffmpeg("-f", "concat", "-safe", 0, "-i", concat, "-i", wavefile, "-i", subtitle,
           "-map", "0:v", "-map", "1:a", "-map", "2:s", "-c:v", "copy",
           "-af", "loudnorm=I=-16:TP=-1.5:LRA=9", "-c:a", "aac", "-ar", "48000", "-b:a", "192k",
           "-c:s", "mov_text", "-metadata:s:s:0", "language=eng", "-disposition:s:0", "0",
           "-metadata", "title=WandFall — Wizard Extraction on Solana", "-movflags", "+faststart",
           "-t", total, output/"WandFall-Demo.mp4")

if __name__ == "__main__":
    main()
