"""Synthesize four original mono spell effects. No samples or external assets."""
import math
from pathlib import Path
import random
import struct
import wave

RATE = 32_000
OUTPUT = Path(__file__).resolve().parents[2] / "client/Assets/DeadDrop/Data/Spells"

def sweep(t, start, glide):
    return math.sin(math.tau * t * (start + glide * t / 2))

def strike(t, at, duration):
    elapsed = t - at
    if elapsed < 0:
        return 0
    return min(elapsed * 450, 1) * math.exp(-elapsed / duration)

def write(name, length, render):
    rng = random.Random(239)
    samples = []
    smooth = 0
    for i in range(round(length * RATE)):
        t = i / RATE
        hiss = rng.uniform(-1, 1)
        smooth = smooth * .92 + hiss * .08
        fade = min(1, t * 250, (length - t) * 70)
        samples.append(render(t, smooth, hiss) * fade)
    dry = list(samples)
    for seconds, volume in ((.067, .17), (.113, .10)):
        delay = round(seconds * RATE)
        for i in range(delay, len(samples)):
            samples[i] += dry[i - delay] * volume
    norm = .85 / max(abs(sample) for sample in samples)
    with wave.open(str(OUTPUT / (name + ".wav")), "wb") as clip:
        clip.setparams((1, 2, RATE, 0, "NONE", "not compressed"))
        clip.writeframes(struct.pack(f"<{len(samples)}h", *(int(sample * norm * 32767) for sample in samples)))

if __name__ == "__main__":
    OUTPUT.mkdir(exist_ok=True)
    write("Spark", .37, lambda t, air, hiss: strike(t, 0, .038) *
          (.62 * sweep(t, 1670, -6200) + .27 * hiss) +
          .31 * strike(t, .018, .07) * sweep(t, 714, -370))
    write("Scatter", .50, lambda t, air, hiss: sum(strike(t, phase, .048) for phase in (0, .023, .042)) *
          (.57 * air + .21 * hiss + .33 * sweep(t, 192, -240)) +
          .17 * strike(t, .06, .09) * sweep(t, 511, -420))
    write("Beam", .62, lambda t, air, hiss: strike(t, 0, .13) *
          (.42 * sweep(t, 272, 490) + .23 * sweep(t, 584, 690) + .18 * sweep(t, 1030, -165) +
           .3 * air * math.sin(math.tau * t * 21)))
    write("Ward", .80, lambda t, air, hiss:
          .47 * strike(t, 0, .16) * sweep(t, 349, 260) +
          .33 * strike(t, .06, .13) * sweep(t, 484, 230) +
          .28 * strike(t, .11, .15) * sweep(t, 703, 160) + .31 * air * strike(t, .02, .1))
