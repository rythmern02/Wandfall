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
    # Torpora (Spark slot): crimson stunning bolt. Sharp electric crack with a crackling tail.
    write("Spark", .42, lambda t, air, hiss: strike(t, 0, .03) *
          (.55 * sweep(t, 2100, -7400) + .35 * hiss) +
          .38 * strike(t, .012, .09) * sweep(t, 620, -330) +
          .22 * hiss * strike(t, .05, .12) * (1 if math.sin(math.tau * t * 47) > .6 else 0))
    # Mortis Verbum (Scatter slot): emerald death curse. Deep rushing roar with a hollow rumble.
    write("Scatter", .78, lambda t, air, hiss: strike(t, 0, .22) *
          (.6 * air + .28 * sweep(t, 96, -40) + .22 * sweep(t, 147, -70)) +
          .32 * strike(t, .02, .16) * sweep(t, 388, -300) +
          .18 * strike(t, .05, .3) * air * math.sin(math.tau * t * 11))
    # Lux Hasta (Beam slot, not offered in R0): golden lance.
    write("Beam", .62, lambda t, air, hiss: strike(t, 0, .13) *
          (.42 * sweep(t, 272, 490) + .23 * sweep(t, 584, 690) + .18 * sweep(t, 1030, -165) +
           .3 * air * math.sin(math.tau * t * 21)))
    # Custos Lucis (Ward): silver guardian. Rising shimmering chord with soft wingbeats.
    write("Ward", 1.2, lambda t, air, hiss:
          .34 * strike(t, 0, .45) * sweep(t, 523, 120) +
          .28 * strike(t, .08, .45) * sweep(t, 659, 140) +
          .24 * strike(t, .16, .45) * sweep(t, 784, 160) +
          .16 * strike(t, .24, .4) * sweep(t, 1047, 200) +
          .2 * air * strike(t, .05, .5) * (.5 + .5 * math.sin(math.tau * t * 14)))
