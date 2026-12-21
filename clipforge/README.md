# ClipForge

Turn a topic or keyword into a finished short video: script, stock footage, voiceover,
subtitles, music and final edit, all automated.

ClipForge is a fork of [MoneyPrinterTurbo](https://github.com/harry0703/MoneyPrinterTurbo)
by harry0703 (MIT license, see `LICENSE`).

## Setup

```bash
cd clipforge
sh scripts/fetch-resources.sh   # downloads fonts and background music (not stored in this repo)
uv sync --frozen
cp config.example.toml config.toml
```

Put an LLM API key and a free Pexels API key into `config.toml` (or enter them in the
WebUI under "Configure provider"). Never commit `config.toml`.

## Run

```bash
sh webui.sh                                   # web interface
uv run python cli.py --video-subject "Your topic" --video-language tr-TR --voice-name tr-TR-EmelNeural
```

Requires Python 3.11+, [uv](https://docs.astral.sh/uv/) and ffmpeg.
