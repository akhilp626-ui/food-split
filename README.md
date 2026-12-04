# Food Split – GST bill splitter

Split a restaurant bill between friends, with GST (5% by default).
Scan the bill with your phone camera and the items, quantities and prices are filled in for you.

**Use it:** open the app link on your phone in Chrome → menu (⋮) → **Add to Home screen** (or **Install app**).
It then opens like a normal app and works offline after the first visit.

## Features
- Add items by hand (name, item, qty, amount without GST) or **scan the bill** with the phone camera / pick a photo.
- Reads bills where the price is on the same line or on the next line, and checks **Qty × Rate = Amount** and the bill **subtotal**.
- Photos can be taken any way up (sideways, upside down).
- Unclear photos are rejected instead of filling the table with wrong values; long bills can be scanned in parts.
- Person column: one name, several names (`Ravi, Anu`) to share an item, or `All` to split it among everyone.
- **Split ×N** turns a qty-2 item into separate rows so different people can take each one.
- Per-person totals with GST, and **Share** the summary to WhatsApp.
- Everything stays on your phone (browser storage). Nothing is uploaded.

## Files
| Path | What it is |
|---|---|
| `docs/` | The phone app (served by GitHub Pages): `index.html`, `manifest.webmanifest`, `sw.js` (offline), `icons/` |
| `FoodSplit.html` | Desktop version of the same page (open directly in Chrome) |
| `tools/make-icons.ps1` | Regenerates the app icons |
| `src/`, `build.ps1` | Earlier Windows .exe version (not needed for the app) |

Bill reading uses the free, open-source [Tesseract.js](https://github.com/naptha/tesseract.js) and runs on the device.
