# WandFall demo edit

Every scene uses moving footage recorded from the Unity WebGL client. The raid sections were filmed with scripted test participants on Solana devnet and the MagicBlock Private Ephemeral Rollup. The narration, original score, captions, and timed spell and impact effects were mixed in post.

- `capture.cjs` records the lobby and practice footage through Playwright.
- `script.json` sets chapter lengths and one continuous paragraph per chapter. The renderer places each recording at its original rate and rejects overruns.
- `voice.py` renders the narration and can regenerate the game’s incantations. It requires Python, `kokoro-onnx`, SoundFile, FFmpeg, and the [Kokoro v1.0 ONNX model and voices](https://github.com/thewh1teagle/kokoro-onnx/releases/tag/model-files-v1.0).
- `render.py` assembles the 50 fps video, burned-in captions, and SRT from the source recordings. Set `motion: true` on a source clip to interpolate movement between its 25 fps capture frames. It requires FFmpeg, Pillow, and NumPy. The layout uses the repository’s Cinzel font and Arial from macOS.

```sh
python tools/demo/voice.py KOKORO_DIR AUDIO_DIR --narration
python tools/demo/render.py EDIT.json AUDIO_DIR OUTPUT_DIR
```

The finished MP4 and SRT are in `client/Builds/WandFallDemo/`. The matching source recordings, `voice-flow/` narration, and `edit-flow.json` are in its `source-recut/` folder.
