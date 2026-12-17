# Relay

**A lab robot that plans ahead, and says why.** Relay runs a small automated lab. It chooses every move, works around broken machines, and signs each step, breakdown and decision.

It is the later stage of the same business as [Countersign](../countersign/README.md), the box that reads lab machines and keeps every reading. Both use the same signed record.

## Run it

**With Docker only:** run `docker compose up --build` in the folder above this one.

**To work on the code**, you need Windows, the .NET 10 SDK and Node.js.

```powershell
./run.ps1
```

It opens `http://localhost:5210`. **Start the day again** resets the lab.

## What is real and what is made up

| Part | Status |
|---|---|
| Planning, re-planning, forecasts, finish times | **Real.** Worked out fresh for every move |
| Surviving a crash | **Real.** Killed four times mid-run: 88 records, none lost or doubled |
| Signed records and the check for changes | **Real.** It also notices if the newest records are deleted |
| Building a new test by dragging steps | **Real.** The planner uses it at once |
| Reading orders in plain English | **Real.** Simple rules offline. The Claude version needs an API key and hasn't been tested |
| The robot, the machines, the tubes and their results | **Made up.** This is the missing hardware |
| Step times, slip rates and the people's lab | **Made up.** My guesses |

## How the planner works

1. List every move that is possible now.
2. Copy the lab for each one, up to 8 copies.
3. In each copy, make that move and play up to 15 hours forward with a simple rule.
4. Add up waiting and lateness. Urgent work counts more.
5. Make the move with the best ending.

The planner and the live lab run the same code in `World.cs`, so the future it imagines follows the same rules as the real thing. The copies hold only what the lab could know: no tube that hasn't arrived, no hint of when a broken machine will be back, and no slips. A test checks that.

**Why not a large language model?** A wrong move can spoil a sample. This planner is repeatable, takes milliseconds and can show the best options it turned down. Claude is used only to read orders.

## What was measured

The same 40 made-up days, with Tester 1 breaking at 11:00:

| Lab | Average time | Urgent on time |
|---|---|---|
| Three people, by hand | 6.8 h | 97% |
| Robot, first come first served | 3.5 h | 76% |
| Robot, urgent first | 3.5 h | 97% |
| **Robot, planning ahead** | **3.0 h** | **99.6%** |

Planning ahead was quicker than "urgent first" on 38 of the 40 days. On a longer run of 200 days it was quicker on 195.

**This shows the planning method, not a real lab.** Change the guesses on the page: with six people and no writing, the people's time falls to 4.3 hours and they finish almost as much by 18:00.

## To connect real machines

`World.cs` decides and `Engine.cs` applies. Today a step ends when the clock says so. With real machines, it would end when the machine reports it. That means one small driver for each machine, plus a real arm, safety guards and the approval work a medicine factory needs.

## Test it

```powershell
dotnet test
```

27 tests check that no tube is lost, no station is overfilled, nothing runs on a broken machine, the planner can't see the future, a held batch really stops, and a restart loses nothing.

[ENGINEERING.md](ENGINEERING.md) lists what was left out on purpose, why, and what production would need.
