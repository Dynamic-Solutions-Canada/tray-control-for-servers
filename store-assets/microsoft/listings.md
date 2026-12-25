# Microsoft Store listing text

`listings.json` is the listing text in the shared `schemaVersion: 1` / `locales` shape (LIST-3), for the app's nine locale identities: `en-US`, `en-CA`, `es-ES`, `fr-FR`, `fr-CA`, `de-DE`, `zh-CN`, `pt-BR` and `ja-JP` (the same set the package manifest declares). Seven records hold wording; `en-CA` is `{ "copyFrom": "en-US" }` and `fr-CA` is `{ "copyFrom": "fr-FR" }`, matching the app's own catalogs. Fields are semantic names, not Partner Center CSV field IDs: when importing, merge into the real Partner Center export and keep its opaque `Field`/`ID` cells. The Store workflow uploads packages, release notes, and the screenshots with each locale's captions from this file; the rest of the listing text is entered by hand in Partner Center from it (LIST-9).

Release notes are not in this file. Each version's "What's new" text is `release-notes/<version>.md` (`en-US`) plus one `release-notes/<version>.<identity>.md` per other wording catalog, the same text the GitHub Release uses (REL-6, LIST-10).

Translated wording uses the same terms as the in-app catalogs (`TrayControlForServers/Localization/Catalogs`) so the listing matches what people see. Every translation, in the listing and in the release notes, was drafted by AI without native-speaker review (LOC-12).

`npm run check:listing` (part of `npm run validate`) checks this file and the current version's notes: the locales and aliases, every field, the limits below, matching caption counts, no em dashes, and that the README tagline is the first sentence of the `en-US` short description.

## Limits

| Text | Limit | Longest draft |
| --- | --- | --- |
| Full description | 4,000 characters | 2,253 (fr-FR) |
| Short description | 270 characters | 237 (de-DE) |
| Features | Up to 20, each up to 200 characters | 15, longest 116 (de-DE) |
| Keywords | Up to 7, each up to 40 characters, 21 words combined | 7 per locale, at most 15 words (es-ES, pt-BR) |
| Screenshot captions | One per screenshot, up to 200 characters | 5 per locale |
| Release notes (`release-notes/`) | 1,500 characters | About 600 (1.0.0) |

## Claims to keep true

- Readings need a Linux server and an SSH key that works without typing a password (one held by the Windows SSH agent counts). Don't promise readings for Windows, macOS or BSD servers, or with passwords. Terminal works with any SSH server.
- "Nothing to install on your servers": a short script runs over the SSH connection and is never saved. Don't say that nothing runs on the server.
- This PC's own figures come from Windows, under the same rules, and can be hidden.
- Readings are taken every second while the tray list or window is open, and every 10 seconds otherwise. Don't say that nothing is read while it is closed. The connection stays open the whole time. There is no history beyond the last minute and no logging; don't call it logging, alerting or uptime monitoring.
- The disk percentage is how much of the time the busiest disk was working, not a share of its top speed; the network percentage is a share of the network card's link speed, not of the internet connection, and is missing where the server doesn't report one. Don't promise disk or network capacity.
- Where a server has several disks, the percentage is the busiest one's; its page lists each. Not in containers.
- Storage covers a server's own disks, looked at once a minute; not network shares. The warning shows in the app only, by limits the user sets.
- Docker containers are looked at every 30 seconds. The app starts, stops, restarts, pulls and recreates, or removes only what the user picks; it never updates anything by itself and never deletes a volume. Stacks that are down show only from the folders the user entered. Recreating needs a compose stack whose files are on the server, so don't promise it for every container. An update means a newer build of the same tag, looked for once a day and only when turned on. Don't promise finding newer versions, private Docker Hub images, or Docker on this PC.
- The app never notifies: status is the tray dot, the tooltip and the window.
- It connects only to servers the user added to its list.
- It never accepts a server's identity. The user confirms a new one in Terminal; a changed one stops the connection with an explanation.
- The editor leaves comments, order and unknown options as they are, and keeps one backup of the version before the last edit. Entries that share a section or come from an included file are read-only.
- Privacy: no account, ads, analytics or telemetry. Server names, readings and settings stay on the PC. Beyond the user's servers, the only network request a Store install makes is the "Our other apps" page fetching the public promo list from GitHub when it opens. With image update checks on (off by default), the user's servers, not the PC, ask the registries their images come from.
- The interface is in English, Spanish, French, German, Simplified Chinese, Brazilian Portuguese and Japanese, following Windows or a choice in Settings. Server names, paths and system names are never translated.
- Requires Windows 11 (the manifest's minimum version) with the OpenSSH client, which Windows 11 installs by default.

## Console-only fields

| Field | Value |
| --- | --- |
| Product name | Tray Control for Servers in every language, untranslated. Reserved 2026-12-23; lapses if nothing is submitted within three months |
| Store ID | `9NCH8BGX7TRD` |
| Package identity | `DynamicSolutionsCA.TrayControlforServers`; publisher `CN=B55B96A5-F10C-49D3-8D0B-7260EDBE7625` (dev builds use `TechnicallyReal.TrayControlForServers`) |
| Category | Developer tools > Utilities, as for Tray Control for WSL |
| Pricing | Paid, US $0.99 (price tier Tier1012, sent by `store-publish.yml`), with a 7-day free trial, in all 240 markets, matching Tray Control for WSL (decided 2026-12-23). The trial and markets are set in Partner Center, not by the workflow (D-014) |
| Age rating | IARC questionnaire: all other app types, No to every question. "Online content" is No because "Our other apps" only lists the publisher's own Store-rated apps |
| Organizational licensing | Not available: Microsoft locks bulk purchases for paid apps |
| Privacy policy URL | https://www.dynamic-solutions.ca/privacy/tray-control-for-servers (live since 2026-12-23; the About page links it) |

## Screenshots

Five dark-mode screenshots, in caption order: a generated hero in each locale (the headline and subline from `heroHeadline` and `heroSubline` beside the real tray list, enlarged; its caption is the subline), the tray list above the taskbar, the Overview page, a server's page, and the Add a server dialog. The servers and their figures are sample data. How they are captured, rendered and checked is in [store-assets/README.md](../README.md).
