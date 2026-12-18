# Relay

**A lab robot that plans ahead, and says why.** Relay runs a small automated lab. It chooses every move, works around broken machines, and signs each step, breakdown and decision.

It is the later stage of the same business as [Countersign](../countersign/README.md), the box that reads lab machines and keeps every reading. Both use the same signed record.

## Run it

With Docker only, run `docker compose up --build` in the folder above this one.

To work on the code, you need Windows, the .NET 10 SDK and Node.js.

```powershell
./run.ps1
```

It opens `http://localhost:5210`. **Start the day again** resets the lab.

## What is real and what is made up

| Part | Status |
|---|---|
| Planning, re-planning, forecasts, finish times | Real. Worked out fresh for every move |
| Surviving a crash | Real. Killed four times mid-run: 88 records, none lost or doubled |
| Signed records and the check for changes | Real. It also notices if the newest records are deleted |
| Building a new test by dragging steps | Real. The planner uses it at once |
| Reading orders in plain English | Real. Simple rules offline, and it asks for anything it can't find. The Claude version needs an API key and hasn't been tested |
| The robot, the machines, the tubes and their results | Made up. This is the missing hardware |
| Step times, slip rates and the people's lab | Made up. My guesses |

## How the planner works

1. List every move that is possible now.
2. Copy the lab for each one, up to 8 copies.
3. In each copy, make that move and play up to 15 hours forward with a simple rule.
4. Add up waiting and lateness. Urgent work counts more.
5. Make the move with the best ending.

The planner and the live lab run the same code in `World.cs`, so the future it imagines follows the same rules as the real lab. The copies hold only what the lab could know: no tube that hasn't arrived, no hint of when a broken machine will be back, and no slips. A test checks that.

A large language model doesn't plan, because a wrong move can spoil a sample. This planner gives the same answer each time, takes milliseconds and can show the best options it turned down. Claude is used only to read orders.

## What was measured

The same 40 made-up days, with Tester 1 breaking at 11:00:

| Lab | Average time | Urgent on time |
|---|---|---|
| Three people, by hand | 6.8 h | 97% |
| Robot, first come first served | 3.5 h | 76% |
| Robot, urgent first | 3.5 h | 97% |
| **Robot, planning ahead** | **3.0 h** | **99.6%** |

Planning ahead was quicker than "urgent first" on 38 of the 40 days, and on 195 of 200 days in a longer run.

The days are made up, so the table compares planning methods only. You can change the guesses on the page: with six people and no writing, the people's time falls to 4.3 hours and they finish almost as much by 18:00.

## Test it

```powershell
dotnet test
```

27 tests check that no tube is lost, no station is overfilled, nothing runs on a broken machine, the planner can't see the future, a held batch stops every unfinished tube of that order, and a restart loses nothing.

## For a code reviewer

`World.cs` is the whole lab as plain data, with no web, database or real clock. The planner copies it to try out futures.

| Piece | Where |
|---|---|
| The lab and its rules | `World.cs` |
| Choosing a move | `Planner.cs` |
| Running it live, signing, and what the screens see | `Engine.cs`, `Engine.Story.cs`, `Engine.View.cs` |
| Saving | `Store.cs`. The lab and its new records go in one transaction, so a crash can't split them. If the key file is missing, Relay refuses to start and says what to do |
| Reading plain-English orders | `OrderReader.cs` |
| The four-lab comparison | `Compare.cs` |

**To connect real machines.** `World.cs` decides and `Engine.cs` applies. Today a step ends when the clock says so. With real machines it would end when the machine reports it. That needs one small driver for each machine, plus a real arm, safety guards and the approval work a medicine factory needs.

### Left out on purpose

This is a demo on one laptop. Production would need all of these.

| Left out | Why | In production |
|---|---|---|
| Checking the lab after a crash | The tubes are made up, so the saved state is the truth | Scan every place before moving again |
| A separate key for each machine | One key signs for the whole lab and sits beside the database. It catches edits by someone without the key, not someone who controls the whole server | Each machine signs with its own key in a chip |
| Sign-in and roles | One visitor plays everyone. Decisions are signed, but don't say who made them | Company sign-in, and a name on every decision |
| A proper scheduling solver | Trying 8 moves with a simple rule takes milliseconds and is easy to explain | Compare with a constraint solver. Ours can't choose to wait for a better moment |
| Plans that match the robot exactly | The timeline uses a quick rule, so it is an estimate | Keep the plan the planner actually chose |
| Trying the Claude reader | It needs an API key. It has never been run | Test it on real orders, with limits on cost |
| Postgres | The lab is one saved state, so one SQLite file is enough. On the free host it starts a new day whenever it wakes | Postgres, as Countersign has |
| Alerts, automatic releases | Nobody is on call for a demo | As in Countersign's notes |
| Browser tests | The rules are tested. The screens were checked by hand | Playwright for the main path |

**Is "Why the robot did that" a real explanation?** Partly. The scores are real: they come from playing out each option. The sentence beside them is picked by simple rules afterwards, from facts anyone can check. It describes the choice, and isn't the reason the maths chose it.
