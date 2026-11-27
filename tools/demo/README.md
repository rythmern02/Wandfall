# WandFall demo edit

The edit uses real WebGL captures, labeled earlier playtest stills, original generated music, local Kokoro narration, and the same incantation and effect clips that ship in the game. Raid #24 ran on devnet with scripted clients. See [the raid record](../../docs/raids/raid-24.json).

- `capture.cjs` records the WandFall WebGL build with Playwright and writes the spell cues used to sync sound.
- `script.json` sets the chapter order, lengths, and narration.
- `voice.py` renders narration and optionally regenerates the four game voice clips. It requires Python, `kokoro-onnx`, SoundFile, FFmpeg, and the [Kokoro v1.0 ONNX model and voices](https://github.com/thewh1teagle/kokoro-onnx/releases/tag/model-files-v1.0).
- `render.py` assembles the MP4 and SRT. It requires FFmpeg, Pillow, NumPy, the Playwright take, a spectator clip, and the earlier playtest stills in `client/Builds/`. Run it on macOS for the bundled layout font paths.

```sh
node tools/demo/capture.cjs http://127.0.0.1:8789/WandFallWebGL/ CAPTURE_DIR
python tools/demo/voice.py KOKORO_DIR AUDIO_DIR --narration
python tools/demo/render.py CAPTURE_DIR AUDIO_DIR OUTPUT_DIR --watch SPECTATOR_CLIP.mp4
```

The preview and final export live in `client/Builds/WandFallDemo/`. The repository keeps editable scripts and README images. The large video and working footage stay with the local build artifacts.
