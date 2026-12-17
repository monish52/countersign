# Coldpass

**No proof, no release.** Coldpass lets five blood sites share one stock, and gives every bag a signed record showing it stayed cold.

**This is an idea we built, measured and set aside.** The comparison page shows what we learned: most of the saving comes from sharing the stock, which is ordinary software.

**It is a practice network and must never be used for real blood.**

## Run it

**With Docker only:** run `docker compose up --build` in the folder above this one.

**To work on the code**, you need Windows, the .NET 10 SDK and Node.js.

```powershell
./run.ps1
```

It opens `http://localhost:5220`. **Start again** goes back to the first morning.

## What is real and what is made up

| Part | Status |
|---|---|
| Suggestions, shortage warnings, emergency search | **Real.** Worked out from the stock and requests in the network |
| Signed readings, with a separate key for each fridge and box | **Real** |
| The bag's passport | **Real.** Rebuilt from signed records alone, including where the bag has been, then checked against the live network |
| Taking bags off the shelf when a record was changed | **Real.** It happens when someone presses the check, not by itself |
| Who made a decision | **Missing.** There is no sign-in, so the record says a medical officer decided, not which one |
| Surviving a crash | **Real.** Killed eight times mid-run: no bag or record doubled, no signature broken. It can step back about a second |
| Fridges, boxes, sensors and locks | **Made up.** This is the missing hardware |
| The city, hospitals, donors and patients | **Made up** |
| Demand, donations, faults and trip costs | **My guesses.** Three can be changed on the page |

I picked the starting morning from 60 tries because it shows every kind of move. The comparison page doesn't use it.

## How a suggestion is made

1. For each bag near its date, count the older bags that will be used before it.
2. Work out the chance that enough patients will need that group in time. Booked patients count as certain.
3. Do the same for every other site, allowing for the drive.
4. Take the move that helps most, update both shelves, and repeat.
5. Drop any trip that would save less than twice its own cost.

**Two rules it can't break:** a bag changes owner only once, and a storage site can send a bag back only with proof it stayed cold.

## What was measured

The same 90 made-up days, averaged over 16 versions:

| Way of working | Blood thrown away | Requests never met |
|---|---|---|
| Paper and phone calls | ₹4.2 lakh | 193 |
| Proof of cold only | ₹4.0 lakh | 176 |
| Shared stock only | ₹1.8 lakh | 76 |
| **Both together** | **₹1.2 lakh** | **70** |

- **The network isn't told the true demand.** Its first guess for each site is up to 40% wrong, and it has to learn.
- **Single runs vary a lot.** "Both together" ran from ₹0.6 to ₹2.0 lakh. It still beat shared stock alone on money in 59 of 60 runs.
- **Most of the saving is ordinary software.** Proof adds about ₹51,000 in 90 days on top of shared stock, after trip costs. On its own it saves almost nothing.
- **It shows how the pieces fit, not what a real network would save.** Every bag is counted at its full charge, so a centre with blood to spare would save less.

## Test it

```powershell
dotnet test
```

31 tests check that no bag is lost, expired blood is never used, the rules on moving bags hold, a bag with missing or changed readings is held, and the passport agrees with the live network for every bag.

[ENGINEERING.md](ENGINEERING.md) lists what was left out on purpose, why, and what production would need.

| Folder | What it holds |
|---|---|
| `src/Coldpass/Network*.cs` | The whole network as plain data and rules, split into bags, cold places, requests and moves. The live page and the comparison both run it |
| `src/Coldpass/Passport.cs` | Rebuilds a bag's proof from signed records |
| `src/Coldpass/Engine.cs`, `Store.cs` | Runs it live, signs and saves |
| `web` | The screens |
