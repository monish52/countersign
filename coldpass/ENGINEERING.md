# Engineering notes

How Coldpass is built, what was left out on purpose, and what real use would need. **It must never be used for real blood as it stands.**

## The idea behind the structure

**The live page and the comparison run the same code.** `Network.cs` and its parts hold the whole network as plain data and rules. **The proof trusts nothing but signed records:** `Passport.cs` works out where a bag has been, and how warm it got, without asking the live network.

| Piece | Where |
|---|---|
| Time, donations and bags | `Network.cs` |
| Fridges, sensors and holding a bag | `Network.Cold.cs` |
| Hospital requests and wards | `Network.Requests.cs` |
| Suggesting and sending moves | `Network.Moves.cs` |
| The proof | `Passport.cs` |
| Running it live and saving | `Engine.cs`, `Store.cs` |

## Problems a review found, now fixed

| Problem | Fix |
|---|---|
| A failed emergency was shown as "All 20 bags arrived" | It says how many never came |
| One bad request could stop the program for good | The site is checked first, and one bad moment no longer ends the loop |
| A bag's route came from unsigned notes | It comes from signed "in" and "out" records |
| A fridge with no readings didn't hold its bags | It does, after the first missed reading |
| A changed record showed on the proof, but the bag could still be used | Checking the signatures takes those bags off the shelf |
| The comparison gave the planner the true demand | Its first guess is now up to 40% wrong. The result barely moved |

## Left out on purpose

This is a demo of an idea we tested and set aside. **In production we would do all of these.**

| Left out | Why | In production |
|---|---|---|
| Real sensors | Warmth comes from a simulation, and bags are held on its true temperature | Hold on signed readings only, and treat late or missing ones as a reason to stop |
| Sign-in for medical officers | One visitor plays everyone. The record says "released", not by whom | A named doctor, signing with their own login |
| Checking signatures before every issue | Someone has to press the check | Check each bag's proof as it leaves the shelf |
| Keys inside the devices | Every key sits in one file beside the database. So it catches edits, not someone who has both | A chip in each fridge and box |
| Medical rules | Simple limits from our research | Rules set by doctors, and a licence |
| Postgres, and saving only what changed | The whole network goes into one SQLite file each second. Fine for five made-up sites, and the free host starts it again whenever it wakes | Postgres, as Countersign has, with tables for bags, trips and requests |
| Browser tests, alerts, automatic releases | One laptop | Browser tests like Countersign's. The rest is in [its notes](../countersign/ENGINEERING.md) |

## Choices a reviewer may question

**The proof and the live network disagree. Which wins?** The proof. It says what doesn't match, and a person decides.

**Is the saving real?** No. It shows how the parts compare in made-up months. The page shows the best and worst run beside each average.

**Why show an idea we set aside?** Because the measurement is the useful part. Most of the saving is ordinary software, so the effort went into Countersign.

## How to check it

```powershell
dotnet test
```
