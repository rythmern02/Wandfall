"""Assemble the WandFall walkthrough exclusively from recorded gameplay."""
import argparse
import json
import math
from pathlib import Path
import subprocess
import textwrap
import wave

import numpy as np
from PIL import Image, ImageDraw, ImageFont

ROOT = Path(__file__).resolve().parents[2]
FONT = ROOT / "client/Assets/DeadDrop/Resources/Cinzel.ttf"
SANS = Path("/System/Library/Fonts/Supplemental/Arial.ttf")
WIDTH, HEIGHT, FPS, RATE = 1280, 720, 50, 24000
GOLD = (237, 198, 123)
WHITE = (240, 243, 255)

SPELL_AUDIO = {"spark": ("Spark", "Torpora"), "scatter": ("Scatter", "MortisVerbum"),
               "guardian": ("Ward", "CustosLucis")}

def ffmpeg(*options):
    subprocess.run(["ffmpeg", "-nostdin", "-hide_banner", "-loglevel", "error", "-y", *map(str, options)], check=True)

def font(size, display=False):
    return ImageFont.truetype(str(FONT if display else SANS), size)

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

def overlay(caption, label, detail, brand, output):
    image = Image.new("RGBA", (WIDTH, HEIGHT))
    d = ImageDraw.Draw(image)
    if brand:
        logo = Image.open(ROOT / "docs/img/wandfall-logo.png").convert("RGBA")
        logo.thumbnail((490, 107), Image.Resampling.LANCZOS)
        image.alpha_composite(logo, ((WIDTH - logo.width) // 2, 114))
    if label:
        left, right = WIDTH-437, WIDTH-28
        d.rounded_rectangle((left, 37, right, 101), radius=9,
                            fill=(8, 13, 29, 223), outline=(103, 124, 173, 180), width=1)
        d.text((left+16, 46), label, font=font(16), fill=GOLD)
        d.text((left+16, 72), detail, font=font(17), fill=WHITE)
    if caption:
        lines = caption_lines(caption, 59)
        top = 641 - 32*(len(lines)-1)
        d.rounded_rectangle((150, top-10, WIDTH-150, top+32*len(lines)+4), radius=11,
                            fill=(5, 9, 21, 228))
        for index, line in enumerate(lines):
            text_center(d, WIDTH//2, top+14+32*index, line, 28)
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

def mix_voice(mix, samples, start):
    first = round(start*RATE)
    # The narration ducks the music and lets it rise smoothly between lines.
    count = min(len(samples), len(mix) - first)
    fade = np.arange(count)
    envelope = np.clip(np.minimum(fade/(RATE*.11), (count-fade)/(RATE*.19)), 0, 1)
    mix[first:first+count] *= (1-.57*envelope)[:, None]
    put_audio(mix, samples, start, .83)

def mix_cues(mix, cues, start):
    folder = ROOT / "client/Assets/DeadDrop/Data/Spells"
    for cue in cues:
        when, kind = start + cue["at"], cue["kind"]
        if kind in SPELL_AUDIO:
            effect, spoken = SPELL_AUDIO[kind]
            put_audio(mix, read_mono(folder / (effect + ".wav")), when, .19)
            put_audio(mix, read_mono(folder / "Voice" / (spoken + ".wav")), when, .11)
            continue
        t = np.arange(round(RATE*.58))/RATE
        envelope = np.minimum(t*80, 1)*np.exp(-t*9)
        if kind == "chest":
            signal = (np.sin(2*np.pi*440*t)+.6*np.sin(2*np.pi*659*t))*envelope
            put_audio(mix, signal.astype(np.float32), when, .075)
        elif kind == "pulse":
            signal = np.sin(2*np.pi*46*t)*envelope
            put_audio(mix, signal.astype(np.float32), when, .24)

def caption_cues(text, start, length):
    phrases = textwrap.wrap(text, width=49, break_long_words=False)
    weights = [len(phrase) + 4 * phrase.count(".") for phrase in phrases]
    offset = start
    for phrase, weight in zip(phrases, weights):
        end = offset + length * weight / sum(weights)
        yield offset, end, phrase
        offset = end

def motion_filter(crop, length, smooth):
    # Correct the 25-to-30 judder without interpolating through cuts or spell flashes.
    interpolation = (
        f"minterpolate=fps={FPS}:mi_mode=mci:mc_mode=aobmc:me=hexbs:search_param=12:vsbmc=1"
        if smooth else f"fps={FPS}"
    )
    return (f"crop={WIDTH}:{crop}:0:0,tpad=stop_mode=clone:stop_duration=0.12,"
            f"{interpolation},trim=duration={length},pad={WIDTH}:{HEIGHT}:0:(oh-ih)/2:0x080c19,"
            "setsar=1,setpts=PTS-STARTPTS")

def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("plan", type=Path, help="JSON edit list with source recordings for each scene")
    parser.add_argument("audio", type=Path, help="Folder of narration beats made by voice.py")
    parser.add_argument("output", type=Path)
    opts = parser.parse_args()
    plan, audio, output = (path.resolve() for path in (opts.plan, opts.audio, opts.output))
    output.mkdir(parents=True, exist_ok=True)
    clips = output / "segments"
    clips.mkdir(exist_ok=True)
    script = json.loads(Path(__file__).with_name("script.json").read_text())
    edits = json.loads(plan.read_text())
    total = sum(scene["seconds"] for scene in script)
    mix = score(total)
    mix = mix.astype(np.float32)
    list_file, srt, at = [], [], 0
    for scene in script:
        shot, seconds = scene["shot"], scene["seconds"]
        edit = edits[shot]
        live_clips = edit["clips"]
        if abs(sum(clip["length"] for clip in live_clips)-seconds) > .01:
            raise ValueError("Clip lengths do not match " + shot)
        inputs, filters = [], []
        for index, clip in enumerate(live_clips):
            source = plan.parent / clip["file"]
            inputs.extend(["-ss", clip["start"], "-t", clip["length"], "-i", source])
            crop = clip.get("height", 630)
            treatment = motion_filter(crop, clip["length"], clip.get("motion", False))
            filters.append(f"[{index}:v]{treatment}[raw{index}]")
        heads = "".join(f"[raw{i}]" for i in range(len(live_clips)))
        filters.append(f"{heads}concat=n={len(live_clips)}:v=1:a=0[v0]")
        layers = [(0, seconds, "", scene["chapter"], edit.get("detail", ""), edit.get("brand", False))]
        voice = read_mono(audio / f"{shot}.wav")
        duration = len(voice) / RATE
        room = seconds - duration
        if room < 0:
            raise ValueError(f"Narration overflows {shot} by {-room:.2f}s. Adjust the script or the cut.")
        lead = min(.42, room*.55)
        mix_voice(mix, voice, at + lead)
        for lo, hi, text in caption_cues(scene["voice"], lead, duration):
            layers.append((lo, hi, text, "", "", False))
            srt.append(f"{len(srt)+1}\n{srt_time(at+lo)} --> {srt_time(at+hi)}\n" +
                       "\n".join(caption_lines(text, 46)))
        mix_cues(mix, edit.get("effects", []), at)
        for index, layer in enumerate(layers):
            lo, hi, caption, label, detail, brand = layer
            still = clips / f"{shot}-layer-{index}.png"
            overlay(caption, label, detail, brand, still)
            inputs.extend(["-i", still])
            filters.append(f"[v{index}][{len(live_clips)+index}:v]overlay=enable='between(t,{lo:.3f},{hi:.3f})'[v{index+1}]")
        fade = f",fade=out:st={seconds-0.6}:d=0.6" if shot == "outro" else ""
        filters.append(f"[v{len(layers)}]{'fade=in:st=0:d=0.3,' if shot == 'intro' else ''}null{fade},format=yuv420p[v]")
        segment = clips / f"{shot}.mp4"
        ffmpeg(*inputs, "-filter_complex_threads", 2, "-filter_complex", ";".join(filters),
               "-map", "[v]", "-t", seconds, "-an", "-c:v", "libx264", "-preset", "veryfast", "-crf", 18, segment)
        list_file.append(f"file '{segment.name}'")
        at += seconds
        print(f"Rendered {shot} at {at}s", flush=True)
    concat = clips / "concat.txt"
    concat.write_text("\n".join(list_file)+"\n")
    subtitle = output / "WandFall-Demo.srt"
    subtitle.write_text("\n\n".join(srt)+"\n")
    wavefile = clips / "mix.wav"
    with wave.open(str(wavefile), "wb") as target:
        target.setparams((2, 2, RATE, 0, "NONE", "not compressed"))
        target.writeframes((np.clip(mix, -.95, .95)*32767).astype("<i2").tobytes())
    ffmpeg("-f", "concat", "-safe", 0, "-i", concat, "-i", wavefile, "-i", subtitle,
           "-map", "0:v", "-map", "1:a", "-map", "2:s", "-c:v", "copy",
           "-af", "loudnorm=I=-16:TP=-1.5:LRA=9", "-c:a", "aac", "-ar", "48000", "-b:a", "192k",
           "-c:s", "mov_text", "-metadata:s:s:0", "language=eng", "-disposition:s:0", "0",
           "-metadata", "title=WandFall — Real Devnet Raid", "-movflags", "+faststart",
           "-t", total, output/"WandFall-Demo.mp4")

if __name__ == "__main__":
    main()
