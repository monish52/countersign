# Countersign, Relay and Coldpass

**Countersign reads lab machines directly and keeps every reading, including the ones nobody used.**

Labs test every batch of medicine, and people still copy the results by hand. Our box plugs into the machines and records each reading as it happens. A quality officer sees them all and decides.

The first version is for medicine factories, for the germ lab that checks their clean rooms. It is designed around a real case: samples that were logged and counted, and that staff confirmed were never collected. US inspectors described it in [a public letter](https://www.fda.gov/inspections-compliance-enforcement-and-criminal-investigations/warning-letters/reliance-life-sciences-private-limited-730801-08182026) in August 2026.

The box signs each reading when it is taken, so a later change shows. Relay and Coldpass are two more working products that use the same signing code.

**Start at the [front page](https://countersign-hazel.vercel.app).** It wakes the live demos while you read.

| Product | What it does | Status | Try it |
|---|---|---|---|
| **[Countersign](countersign/README.md)** | A box with plug-in modules reads lab machines through a port, a file or a camera. A reading left out with no reason always goes to the quality officer | **The business. Start here** | [Open](https://countersign-3ydw.onrender.com) |
| **[Relay](relay/README.md)** | A robot lab that plans ahead and explains its moves | A later stage of the same business | [Open](https://relay-9zh8.onrender.com) |
| **[Coldpass](coldpass/README.md)** | Shares blood stock between five sites, with proof that each bag stayed cold | An idea we tested and dropped | [Open](https://coldpass.onrender.com) |

The live demos sleep when nobody is using them, so the first click can take a minute or two.

In Countersign, every practice PIN is 1234. Press **Guided demo** at the bottom left for a tour of about four minutes.

**Only the hardware is simulated:** the lab machines, scanner, camera, box, robot and fridges. The software, signing, storage and checks are real. The people, batches and readings are made up. No real machine has been connected yet. Each README has a table of what is real.

## Run it yourself

You only need [Docker](https://www.docker.com/products/docker-desktop/).

```
docker compose up --build
```

Countersign opens on http://localhost:5200, Relay on http://localhost:5210 and Coldpass on http://localhost:5220. The first build takes several minutes.

To work on the code, see the README in each folder.

## How it is built

| | Countersign | Relay | Coldpass |
|---|---|---|---|
| **Server** | .NET 10 | .NET 10 | .NET 10 |
| **Database** | Postgres | SQLite, one saved simulation | SQLite, one saved simulation |
| **Screens** | React, TypeScript | React, TypeScript, three.js | React, TypeScript |
| **Live updates** | SignalR | SignalR | SignalR |
| **Tests** | 155 for the server and the box, 4 for the screens' code, and [BROWSER TESTS] that use the app in a browser | 27 | 31 |

Relay and Coldpass need files from the `countersign` folder, so keep the three folders side by side.

## Is it safe?

It is a practice demo with made-up data. [SECURITY.md](SECURITY.md) lists what is protected, with the test for each, how it is hosted, and **every gap we know of**.

## What was left out, and why

Each product has an `ENGINEERING.md`. It lists what was left out on purpose, why, and what production would need: [Countersign](countersign/ENGINEERING.md), [Relay](relay/ENGINEERING.md), [Coldpass](coldpass/ENGINEERING.md).
