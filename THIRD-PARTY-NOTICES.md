# Third-party notices

## Runtime and libraries

- **.NET 10 / WPF / Windows Forms** — MIT, Microsoft. Self-contained publish includes the runtime.
- **Windows.Media.Ocr** — in-box Windows component; no model files are redistributed.
- **ModelContextProtocol (C# SDK)** — Apache-2.0, modelcontextprotocol.
- **Microsoft.Extensions.Hosting / Logging** — MIT, Microsoft.
- **xUnit** — Apache-2.0, xUnit.net project.
- **Vortice.Windows** — MIT, Amer Koleci (only if WGC is enabled in a future build; not referenced by v1).
- **RapidOcrNet 4.2.0** — Apache-2.0, RapidAI. Used for local Chinese OCR.
- **Clipper2 2.0.0** — Boost Software License 1.0, Angus Johnson. Transitive dependency of RapidOcrNet.
- **RapidOCR PP-OCRv5 models** — Apache-2.0, RapidAI. The build includes:
  - `ch_PP-OCRv5_mobile_det.onnx` and `ch_PP-LCNet_x0_25_textline_ori_cls_mobile.onnx` from the RapidOcrNet package.
  - `ch_PP-OCRv5_rec_mobile.onnx` (SHA-256 `5825fc7ebf84ae7a412be049820b4d86d77620f204a041697b0494669b1742c5`) from RapidAI/RapidOCR.
  - `ppocrv5_dict.txt` (SHA-256 `d1979e9f794c464c0d2e0b70a7fe14dd978e9dc644c0e71f14158cdf8342af1b`) from RapidAI/RapidOCR.
- **Microsoft.ML.OnnxRuntime** — MIT, Microsoft.
- **SkiaSharp 3.119.1 / SkiaSharp.NativeAssets.Win32** — MIT, Microsoft. Used for PDF export and included as native `libSkiaSharp.dll`; no non-OSI PDF library is shipped.
- **Avalonia 11.3.23 / Avalonia.Desktop / Avalonia.Themes.Fluent** — MIT, AvaloniaUI OÜ. Used only by the separate macOS build; not linked into the Windows build.
- **HarfBuzzSharp 8.3.1.1, SkiaSharp 2.88.9, Tmds.DBus.Protocol 0.21.3, MicroCom.Runtime 0.11.0** — MIT-compatible dependencies of Avalonia on macOS.
- **FFmpeg 9.0.1 (win32-x64 static build)** — GPL-3.0-or-later. The bundled `ffmpeg.exe` is used only for optional MP4 screen recording. Source: https://ffmpeg.org/; corresponding source archive: https://ffmpeg.org/releases/ffmpeg-9.0.1.tar.xz; the accompanying license is `dependencies/ffmpeg-LICENSE.txt`. This build is GPLv3 and is compatible with Astra Search's GPL-3.0-or-later distribution.
- License texts for Apache-2.0, BSL-1.0 and MIT are shipped in `LICENSES/`. The application and installer also carry `LICENSE`, `NOTICE.md` and this file.

## Design assets

- `src/AstraSearch.Desktop/Assets/hero-whale.png` (星鲸) and `galaxy.png` (银河) are original owner-supplied artworks used in the optional night theme; `Assets/theme/night-*.jpg|png` are blurred/derived versions of the same material.
- `Assets/Cursors/star-*` are the owner-supplied 星辰/星轨 cursor files; they are used when the user selects the 星辰 style.
- `Assets/app.ico` is generated from the reticle. `Assets/app-night.ico` and `app-night.png` are derived from the 星鲸 night material for the night theme.
- The shipped `Assets/Cursors/reticle.*` and `dragging.*` are generated monochrome reticles (white arms, black edge, vermilion centre) made by the project's own build script, not third-party art.

**Attribution and license:** the owner-supplied night-theme artworks, cursor files and their derivatives are Copyright (C) 2026 凛枫 (Linfeng), and are distributed with Astra Search under the GNU General Public License version 3 or later (GPL-3.0-or-later), the same license as the application. Anyone redistributing a modified build must retain the attribution to 凛枫 (Linfeng) and this notice. If these assets are extracted and reused outside Astra Search, keep this attribution and state the license.


## Fonts

The UI references system fonts only: Segoe UI, Microsoft YaHei UI, Georgia, Consolas, Segoe Fluent Icons. No font files are redistributed.

## Translation glossaries

- **ECDICT** — MIT, skywind3000/ECDICT. `data/glossaries/general.tsv` is a compact projection of word/translation pairs; see `data/glossaries/LICENSES/ECDICT-MIT.txt`.
- **MeSpEn_Glossaries** — CC BY 4.0, Secretaría de Estado para el Avance Digital (SEAD), 2018, via Zenodo 2205690. The Chinese-English medical subset is used as terminology hints; see `data/glossaries/LICENSES/MeSpEn-CC-BY-4.0.txt`.
- **English-Chinese Chemical Glossary** — MIT, 1999XIAOZHANG/chemical-glossary. Used for `chemistry.tsv`; see `data/glossaries/LICENSES/chemical-glossary-MIT.txt`.
- **Astra Search curated glossaries** — `daily.tsv`, `computer.tsv`, `network.tsv`, `documents.tsv`, `research.tsv`, `legal.tsv`, `finance.tsv`, `science.tsv`, and `dialogue.tsv` are original high-frequency terminology compilations created for Astra Search. They are distributed under GPL-3.0-or-later with the application and do not copy third-party dictionary text.
- **Astra multilingual table** — `multilingual.tsv` is an original four-column concept table (`source`, `target`, `source_lang`, `target_lang`) covering everyday and professional terms across Simplified Chinese, English, Japanese, Korean, French, German, Spanish, Russian, and Arabic. It is distributed under GPL-3.0-or-later with the application.
- Custom imported dictionaries remain the user's responsibility. Astra Search stores glossary data locally and sends only the short terminology block that matches the current selection when a translation request is made.
