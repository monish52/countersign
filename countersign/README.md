# Countersign

Countersign reads lab machines directly and keeps every reading, including the ones nobody used.

Labs test every batch of medicine, and people still copy the results by hand. Our box plugs into the machines and records each reading as it happens. A quality officer sees them all and decides.

## One plate's story

A medicine factory has to check the air in its clean rooms for germs. It uses a plate, a small dish that germs can grow on. Air is drawn over the plate, the plate is kept warm for days, and then somebody counts the spots that grew.

1. The box prints a numbered label. From now on, this plate is expected back.
2. Meera, the analyst, scans the plate and the code on the room's door. A machine called an air sampler draws 1,000 litres of air over the plate and reports the amount itself.
3. She scans the plate into the incubator, a cabinet that keeps it warm. It has to stay for at least 48 hours, between 30 and 35 °C. The incubator reports its own temperature.
4. Three days later she photographs the plate. The software counts the spots and works out how many there are in 1,000 litres of air. The limit is 10.
5. Meera signs. Farah, the quality officer, sees every step, and approves or rejects the test.

The practice lab also has a plate that skipped most of this. It has a label and a count of 2, which would pass. But nobody scanned it in the room or into the incubator, and there is no photo. The count and the litres of air were typed by hand. Farah sees this:

> **This plate was never collected.** Nobody scanned it in the room. Ask who had it, and where the count came from.

US inspectors described a case like this at a real factory in [a public letter in August 2026](https://www.fda.gov/inspections-compliance-enforcement-and-criminal-investigations/warning-letters/reliance-life-sciences-private-limited-730801-08182026). That is why the first version is for the germ lab. Everyone and everything in the practice lab is made up.

## Run it

With Docker only, run `docker compose up --build` in the folder above this one.

To work on the code you need Windows, the .NET 10 SDK, Node.js, and Docker for the Postgres database.

```powershell
./run.ps1
```

It opens `http://localhost:5200`. Every practice PIN is 1234. **Guided demo**, at the bottom left, is a tour of about four minutes. To start again, click your name at the bottom left and choose **Start the practice lab again**.

## How a reading travels

```mermaid
flowchart TD
    port["Port module<br/>scale, pH meter, air sampler, incubator"] --> box
    file["File module<br/>glove leak tester, HPLC"] --> box
    camera["Camera module<br/>germ plate, meter with no port"] --> box
    box["Box on the bench<br/>signs it, numbers it, saves it to disk"] -->|"sent when the network is up"| server
    server["Server<br/>checks the signature and the number"] --> store[("Postgres")]
    store --> rules["Plain rules<br/>what is missing, left out or typed?"]
    analyst["Analyst<br/>gives reasons, then signs"] --> rules
    rules --> officer["Quality officer<br/>sees every reading, decides, signs"]
    paper["Optional: a handwritten sheet"] -.-> rules
```

The box saves a reading before it says it worked, so a power cut can't lose it. The server accepts only the next number from each box. A repeat is ignored and a gap is refused, so a missing reading shows.

Every reading shows how it got here: **From the machine**, **Read from a photo** or **Typed by hand**. It also shows what happened to it:

| Label | Meaning |
|---|---|
| Used | Counts towards the result |
| Not used | The analyst set it aside and gave a reason. It is still shown |
| No reason given | It was left out and nobody said why. The quality officer is always warned |
| Came after signing | It arrived after the analyst signed, because the box was offline. It never replaces the signed result, and the officer is always warned |

A reason never changes the reading, and never hides one that would have failed the test. Every typed number is reported to the officer, even when a machine answers later.

Readings that belong to no test, such as a trial run under a made-up name, are listed on the overview. The practice lab has one, called TRIAL-1.

## The machines in the list

| Machine | Module | What it gives |
|---|---|---|
| Scale | Port | Weight |
| pH meter | Port | Acidity |
| Air sampler | Port | Litres of air drawn |
| Incubator | Port | Temperature |
| Glove leak tester | File | Pressure lost by a glove. Some filling cabinets have built-in gloves, and a hole lets germs in |
| HPLC | File | How much medicine is in a tablet |
| Plate camera | Camera | Spots on a germ plate |
| Conductivity meter | Camera | Water purity, read from its display |

All eight are simulated. [ENGINEERING.md](ENGINEERING.md#how-a-new-machine-is-added) shows what it takes to add one.

## What is real and what is simulated

| Part | Status |
|---|---|
| Signing, numbering and linking every record | Real. Each box has its own key |
| Saving readings while the network is down, and sending them later | Real |
| Port module | Real code that reads a machine's text. The scale uses its maker's published format, MT-SICS. The other three use simple formats we made up |
| File module | Real. It watches a folder and copies each file as it appears. The practice machines write the files, in our own layout |
| Camera module | Counting spots and reading a display are real, and tested only on drawn pictures. **The box can't take a picture itself yet.** In the demo, the web page sends it: a drawn plate or display, or a plate seen by your own webcam |
| Scanner and label printer | Simulated. The record of each scan and label is real |
| Rules, reasons, sign-off, audit trail and site report | Real |
| The box | It runs as a program on the same computer. Its key sits in a file, where a product would use a security chip |
| People, batches and readings | Made up |

### Where AI is used

A number that comes through a port or a file is copied exactly, with no AI. If the box can't understand a line, it records nothing.

Spots are counted with ordinary image processing. A small neural network reads the meter's display, and the box signs that number at once. The analyst then says "Yes" or "No, the camera misread it". A "no" stays in the record with that reason. The checks are plain rules, so the same readings always give the same answer.

With an API key for Claude, Anthropic's online AI service, the software can also read photos of handwritten sheets and draft the officer's notes. It is optional, needs your own key, and is off in the demo.

## If the lab still writes by hand

Three of the tests can be kept on paper: strength, water content and a simple germ count. To try it, start a water content test and choose **Keep this test on paper instead** before the first reading. The software reads the handwritten sheet and compares it with the machines. The box can also print a numbered sticker for each weight or machine result, to stick on the sheet in place of writing.

The built-in reader works offline, on flat scans of our own form. To try the Claude reader, set `ANTHROPIC_API_KEY` first. The photo then goes to Anthropic, so use made-up data only.

## What was measured

| Check | Result | What it doesn't show |
|---|---|---|
| The practice month of made-up tests | Raises exactly the 30 problems we expect | We wrote both the problems and the rules |
| Spots on 31 drawn plates, with 0 to 30 spots | All right | Real plates have glare, bubbles and spots that touch |
| Numbers on 500 drawn displays | All right | It knows one style of display |
| Handwritten entries on 100 new drawn sheets | 831 of 831 right | It knows only the two handwriting fonts the sheets are drawn with. Real handwriting will be worse |

## What stays with people

The box records what machines said. These still need a person:

- The right weight of the wrong powder
- A reading from a machine that isn't connected
- A clean plate scanned and photographed in place of the real one
- A test that was never started
- A reading filed under the wrong test. The box trusts whichever test is open on the bench screen
- Managers who order false records

## Test it

```powershell
dotnet test
```

This runs the 210 tests. They include whole runs of the box against a live server. They start their own Postgres, so Docker must be running.

26 more tests use the app in a browser, the way a person would. Start the app first, then:

```powershell
cd web
npm run e2e
```

They leave test data behind, and one of them changes a stored record on purpose. Start the practice lab again afterwards.

[ENGINEERING.md](ENGINEERING.md) says what each folder holds, lists what the software promises with the test for each promise, and explains what was left out.
