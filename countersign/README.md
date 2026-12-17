# Countersign

**The paper has to agree with the machine.** Countersign compares handwritten lab sheets with signed records from the bench, and shows a quality officer every place they disagree.

## Run it

**With Docker only:** run `docker compose up --build` in the folder above this one.

**To work on the code**, you need Windows, Docker (for the Postgres database), the .NET 10 SDK and Node.js.

```powershell
./run.ps1
```

It opens `http://localhost:5200`. Every practice PIN is 1234. To start the practice lab again, click your name at the bottom left.

## What is real and what is made up

| Part | Status |
|---|---|
| Signing, numbering and linking every bench record | **Real.** Each box has its own ECDSA key |
| Saving records while the network is down and sending them later | **Real** |
| Reading a scale's text output | **Real code** for the published MT-SICS format. Not yet tried on a real scale |
| Reading handwriting on a flat scan of our form | **Real.** A small network, trained by us, that runs offline |
| Reading photos of real handwriting | **Built, not tested.** It uses Claude and needs an API key |
| Stickers: printing records, square codes, finding a missing, made-up or misplaced one | **Real.** Tested on drawn sheets, not on a real label printer or a photographed sheet |
| Checking for a signature across a sticker | **Real**, on flat scans of our form only |
| Counting colonies on a plate photo | **Real image processing**, tested only on drawn plates |
| Comparing, deciding, signing, audit trail, report | **Real** |
| The scale, scanner, camera, label printer and lab machine | **Made up.** This is the missing hardware |
| The box's security chip | **Made up.** The key sits in a file |
| People, batches, readings | **Made up** |

## How it fits together

```
scale, scanner, camera                     handwritten sheet
        |                                         |
   Bench box  (signs, numbers, saves)        Sheet reader  (offline, or Claude)
        |                                         |
        +-------> Intake ---> database <----------+
                                 |
                              Checker   (plain rules, no AI)
                                 |
                          Quality officer  (confirms or clears, signs with a PIN)
                                 |
                            Audit trail
```

**The AI reads. The rules compare. A person decides.** The AI never judges a sample.

| Folder | What it holds |
|---|---|
| `src/Countersign.Core` | Test methods, the rules, signatures, the scale format. No database, no web |
| `src/Countersign.Imaging` | Draws sheets and plates, reads handwriting, counts colonies |
| `src/Countersign.Server` | The API, the database and live updates |
| `src/Countersign.Box` | The program that would run inside the bench box |
| `web` | The screens, in React and TypeScript |
| `tools/Countersign.Train` | Trains the handwriting reader and measures it |
| `tests` | 103 tests, including whole runs of the box against a live server. They start their own Postgres, so Docker must be running |

## Stickers

Saving a weight or a machine result prints a numbered sticker. The analyst sticks it on the sheet and signs across its edge.

- **The sticker's number is its signed record's number.** So a sticker that isn't on the sheet points straight to the reading someone left out.
- **The words on it are never trusted.** The software reads the square code and takes the number from the signed record.
- **Every print is recorded,** so a second copy shows up.
- **Germ counts stay handwritten,** because a person does the counting.

## Made for Indian labs

| What happens | What the product does |
|---|---|
| Power or network cut | The box saves each record before it says it worked, and sends it later |
| Printer off or out of labels | Write by hand as before. Nothing is flagged |
| A spill, a fan shaking the scale | One tap adds a reason, and a repeat becomes a small question |
| Printouts must be signed and dated by the person who did the work | A sticker with no signature across it is flagged |
| Heat and damp | Use a ribbon printer, not heat-printed paper. The scanned sheet is kept too |

Still missing: the box doesn't know who is at the bench, and the screens are only in English.

## Choices worth explaining

- **The box pushes, and the server only accepts the next number.** A repeat is ignored and a gap is refused, so a lost connection can't lose or double a record.
- **A problem is withdrawn only when good evidence explains it.** If a record fails its signature, or the record behind a problem is deleted, the problem stays and nobody can approve the sample. A problem that is withdrawn is kept on record, not deleted.
- **The reader says when it isn't sure.** Below 85% confidence, nothing is compared until a person confirms the entry.
- **A remark lowers a repeat from critical to minor.** Honest people repeat work, so the app asks for a decision and doesn't accuse. A failing run that was left out stays critical whatever the remark says.
- **A new test is data, not code.** See `TestMethod.cs`.
- **A sheet can't be swapped quietly.** A new sheet that replaces one with open problems raises a problem of its own.
- **One writer at a time.** Each audit line carries the hash of the one before it. So every write takes a Postgres lock first, and two people can't both link to the same line.

[ENGINEERING.md](ENGINEERING.md) lists everything left out on purpose, why, and what production would need.

## What was measured

| Check | Result | What it doesn't show |
|---|---|---|
| Offline reader on 100 new sheets | 831 of 831 entries right | It knows only the two handwriting fonts used to draw the sheets, Kalam and Patrick Hand. Real handwriting will be worse |
| Problems planted in the practice month | All 20 raised | We wrote both the problems and the rules |
| Plate counter on 39 drawn plates | All right | Real plates have glare, bubbles and colonies that touch |

## What it can't catch

- The right weight of the wrong powder
- A weighing on a scale with no box
- A real sticker copied with different words on it. The software uses the signed number, but a person reading the paper could be fooled
- A blank plate scanned in place of the real one
- Managers who order false records
- A real photo, yet. The practice box signs the picture it is given. A real box has to take the picture itself, and that part isn't written

## Turn on the Claude reader

Set `ANTHROPIC_API_KEY` before you run it. The sheet photo then goes to Anthropic, so use made-up data only. If the call fails, the offline reader takes over.

## Connect a real scale

Start the box with the scale's port: `--ScalePort COM3`. It expects 9600 baud, 8-N-1 and the MT-SICS format.

## Test it

```powershell
dotnet test
```

Before real use it would need single sign-on, backups, a security chip, encrypted connections, checks on real sheets, and the formal testing that drug rules require.
