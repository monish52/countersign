# Countersign, Relay and Coldpass

Three working products that share one idea: **a signed record of what really happened.**

**Start at the [front page](https://countersign-hazel.vercel.app).** It wakes the live demos while you read.

| Product | What it does | Status | Try it |
|---|---|---|---|
| **[Countersign](countersign/README.md)** | Compares handwritten lab sheets with signed records from the bench, and shows a quality officer every place they disagree | **The business. Start here** | [Open](https://countersign-3ydw.onrender.com) |
| **[Relay](relay/README.md)** | A robot lab that plans ahead and explains its moves | A later stage of the same business | [Open](https://relay-9zh8.onrender.com) |
| **[Coldpass](coldpass/README.md)** | Shares blood stock between five sites, with proof that each bag stayed cold | An idea we tested and dropped | [Open](https://coldpass.onrender.com) |

**The live demos sleep when nobody is using them,** so the first click can take about a minute.

**Only the hardware is made up:** the scale, scanner, camera, robot and fridges. So are the people, batches and readings. Each README has a table of what is real.

**In Countersign**, every practice PIN is 1234. Press **Guided demo** at the bottom left for a short tour.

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
| **Tests** | 103, and 4 for the screens | 27 | 31 |

Relay and Coldpass use Countersign's signing code, so keep the three folders side by side.

## Is it safe?

It is a practice demo with made-up data. [SECURITY.md](SECURITY.md) lists what is protected, with the test for each, how it is hosted, and **every gap we know of**.

## What was left out, and why

Each product has an `ENGINEERING.md`. It lists what was left out on purpose, why, and what production would need: [Countersign](countersign/ENGINEERING.md), [Relay](relay/ENGINEERING.md), [Coldpass](coldpass/ENGINEERING.md).
