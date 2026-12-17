# Engineering notes

How Relay is built, what was left out on purpose, and what a real robot lab would need.

## The idea behind the structure

**The planner and the live lab run the same code.** `World.cs` is the whole lab as plain data, with no web, database or real clock. The planner copies it to try out futures, so what it imagines follows the same rules as what happens.

| Piece | Where |
|---|---|
| The lab and its rules | `World.cs` |
| Choosing a move | `Planner.cs` |
| Running it live, signing, and what the screens see | `Engine.cs`, `Engine.Story.cs`, `Engine.View.cs` |
| Saving | `Store.cs`. The lab and its new records go in one transaction, so a crash can't split them |
| Reading plain-English orders | `OrderReader.cs` |
| The four-lab comparison | `Compare.cs` |

## Problems a review found, now fixed

| Problem | Fix |
|---|---|
| **The planner could see the future in its own comparison.** It knew when each tube would arrive | Its copies now hold only what the lab could know. Measured again: 3.0 hours, against 3.5 for the simple rules |
| "Hold the batch" only wrote a note | It stops every unfinished tube of that order |
| A missing key file wiped the history | Relay refuses to start and says what to do |
| Deleting the newest records went unnoticed | The check compares the history with what the lab knows it signed |
| Order reading guessed. "A batch of 12" became batch "of" | It asks for anything it can't find |

## Left out on purpose

This is a demo on one laptop. Each item would add real complexity and show nothing new here. **In production we would do all of them.**

| Left out | Why | In production |
|---|---|---|
| Real machines | There are none. A step ends when the clock says so | A driver for each machine, and a step ends when the machine reports it |
| Checking the lab after a crash | The tubes are made up, so the saved state is the truth | Scan every place before moving again. The saved state is only a guess about where things are |
| A separate key for each machine | One key signs for the whole lab, and it sits beside the database. So it catches edits, not someone who has both | Each machine signs with its own key in a chip |
| Sign-in and roles | One visitor plays everyone. Decisions are signed, but don't say who made them | Company sign-in, and a name on every decision |
| A proper scheduling solver | Trying 8 moves with a simple rule takes milliseconds and is easy to explain | Compare with a constraint solver. Ours can't choose to wait for a better moment |
| Plans that match the robot exactly | The timeline uses a quick rule, so it is an estimate | Keep the plan the planner actually chose |
| Trying the Claude reader | It needs an API key. **It has never been run** | Test it on real orders, with limits on cost |
| Postgres | The lab is one saved state, so one SQLite file is enough. On the free host it starts a new day whenever it wakes | Postgres, as Countersign has |
| Alerts, automatic releases | Nobody is on call for a demo | The same as Countersign's notes |
| Browser tests | The rules are tested. The screens were checked by hand | Playwright for the main path |

## Choices a reviewer may question

**Is "Why the robot did that" a real explanation?** Partly. The scores are real: they come from playing out each option. The sentence beside them is picked by simple rules afterwards, from facts anyone can check. It describes the choice. It isn't the reason the maths chose it.

**Why not a language model as the planner?** A wrong move can spoil a sample. This gives the same answer each time, in milliseconds.

**Who does the signature protect against?** Someone who edits the database without the key. Not someone who controls the whole server.

## How to check it

```powershell
dotnet test
```
