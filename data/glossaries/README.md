# Translation glossaries

Astra Search sends only the terms that match the current selection to the
active cloud translation model. Full dictionary data stays local.

## Built-in sources

- `general.tsv` — English-Chinese senses derived from ECDICT (MIT; see
  LICENSES/ECDICT-MIT.txt). The file is a compact two-column projection of
  word/translation; it can be regenerated from the upstream `ecdict.csv`.
- `medical.tsv` — curated medical terms plus the Chinese-English subset of
  MeSpEn_Glossaries (CC BY 4.0; see LICENSES/MeSpEn-CC-BY-4.0.txt).
- `chemistry.tsv` — English-Chinese chemical and materials terminology from
  the MIT-licensed chemical-glossary project (see
  LICENSES/chemical-glossary-MIT.txt), 151,337 entries.
- `daily.tsv` — everyday spoken phrases for travel, shopping, dining,
  health, emergencies, and polite conversation.
- `computer.tsv` — computer science, software engineering, cloud, and AI
  terminology.
- `network.tsv` — networking, protocols, and defensive security terminology.
- `documents.tsv` — official documents, business writing, proposals, and
  technical documentation.
- `research.tsv` — academic research, writing, statistics, publishing, and
  research-ethics terminology.
- `legal.tsv`, `finance.tsv`, `science.tsv`, `dialogue.tsv` — curated
  high-frequency professional and conversational terminology.
- `multilingual.tsv` — a four-column concept table
  (`source`, `target`, `source_lang`, `target_lang`) covering everyday and
  professional terms across Simplified Chinese, English, Japanese, Korean,
  French, German, Spanish, Russian, and Arabic. Generate additional language
  pairs as explicit rows; the app only uses rows matching the requested
  target.

All curated packs above are original compilations for Astra Search by
凛枫 (Linfeng) and project contributors, distributed under
GPL-3.0-or-later together with the application. They contain no text copied
from a third-party dictionary unless that source is named in
`THIRD-PARTY-NOTICES.md` and `LICENSES/`. The app stores them locally; only
the short terminology block that matches the current selection is sent to the
cloud model when translation is requested.

## Importing

Settings → 翻译词库 accepts TSV/CSV/TXT. Two-column files are read as
source/target pairs and are used for Simplified Chinese or English targets.
Three- and four-column files may declare explicit language pairs
(`source`, `target`, `source_lang`, `target_lang`) and can target any
language the app supports. The file is copied into
`%LOCALAPPDATA%\AstraSearch\glossaries` and can be enabled or disabled
independently; imported dictionaries remain the user's responsibility.

These packs are terminology hints, not a replacement for the model's
sentence-level understanding; the prompt explicitly requires translating
whole sentences in context.
