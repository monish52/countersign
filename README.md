# Countersign and Relay

**Countersign reads lab machines directly and keeps every reading, including the ones nobody used.**

Labs test every batch of medicine, and people still copy the results by hand. Our box plugs into the machines and records each reading as it happens. A quality officer sees them all and decides.

The first version is for the germ lab that checks the clean rooms of a medicine factory. It is designed around a real case: samples that were logged and counted, and that staff confirmed were never collected. US inspectors described it in [a public letter](https://www.fda.gov/inspections-compliance-enforcement-and-criminal-investigations/warning-letters/reliance-life-sciences-private-limited-730801-08182026) in August 2026.

**Start at the [front page](https://countersign-hazel.vercel.app).** It wakes the live demos while you read.

| Product | What it does | Status | Try it |
|---|---|---|---|
| [Countersign](countersign/README.md) | A box with plug-in modules reads lab machines through a port, a file or a camera. It signs each reading as it is taken, so a later change shows. A reading left out with no reason always goes to the quality officer | The business. Start here | [Open](https://countersign-3ydw.onrender.com) |
| [Relay](relay/README.md) | A robot lab that plans ahead and explains its moves. It uses the same signing code | A later stage of the same business | [Open](https://relay-9zh8.onrender.com) |

The live demos sleep when nobody uses them, so the first click can take a minute or two. In Countersign, every practice PIN is 1234. Press **Guided demo** at the bottom left for a tour of about four minutes.

Only the hardware is simulated: the lab machines, scanner, camera, box and robot. The software, signing, storage and checks are real. The people, batches and readings are made up.

## Run it yourself

You only need [Docker](https://www.docker.com/products/docker-desktop/).

```
docker compose up --build
```

Countersign opens on http://localhost:5200 and Relay on http://localhost:5210. The first build takes several minutes. To work on the code, see the README in each folder.

## How it is built

| | Countersign | Relay |
|---|---|---|
| Server | .NET 10 | .NET 10 |
| Database | Postgres | SQLite, one saved simulation |
| Screens | React, TypeScript | React, TypeScript, three.js |
| Live updates | SignalR | SignalR |
| Tests | 212 for the server and the box, 4 for the screens' code, 28 that use the app in a browser | 27 |

Relay needs files from the `countersign` folder, so keep the two folders side by side.

## Removed

An earlier third demo, Coldpass, shared blood stock between sites. I built it, tested the idea and set it aside. Its code was removed from this repo on 18 December 2026 and is in the git history only. Nothing here uses it.

## More detail

- [How I got here](https://countersign-hazel.vercel.app/thinking.html): the reasoning, from gene editing to a lab bench. Every number has its source in [thinking/claims.md](thinking/claims.md), and the real case is in [thinking/first-customer.md](thinking/first-customer.md).
- [The box as a 3D model](https://countersign-hazel.vercel.app/device/): turn it, click a part, pull it apart. It is a design. No box has been made.
- [SECURITY.md](SECURITY.md): what is protected, with the test for each, how it is hosted, and what production would add. It is a practice demo with made-up data.
- [countersign/ENGINEERING.md](countersign/ENGINEERING.md): for a code reviewer. Each promise with its test, the design choices, and what was left out.
- [Relay's README](relay/README.md#for-a-code-reviewer) has the same notes for Relay.
