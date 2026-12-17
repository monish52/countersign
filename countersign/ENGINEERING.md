# Engineering notes

How Countersign is built, what was left out on purpose, and what a real factory would need.

## The structure

**The AI reads. The rules compare. A person decides.** Each is a separate piece of code.

| Folder | Job | Good place to start reading |
|---|---|---|
| `Countersign.Core` | Rules and signatures. No database, no web, no AI | `Checker.cs` |
| `Countersign.Imaging` | Reads pictures | `HandwritingReader.cs` |
| `Countersign.Server` | `Endpoints` take requests, `Lab` changes things, `Comparison` runs the rules, `Data` stores | `Lab.cs` |
| `Countersign.Box` | Runs on the bench. Must work without the server | `BoxState.cs` |
| `web` | The screens. They decide nothing | `pages/bench/Work.tsx` |

## Promises, and the test that proves each one

| Promise | Test |
|---|---|
| A saved record survives a power cut | `Work_done_offline_survives_a_power_cut_and_arrives_later` |
| Nothing is lost or counted twice | `A_lost_answer_does_not_lose_or_double_a_record` |
| The box never signs a record the server couldn't store | `The_box_never_signs_a_name_the_server_could_not_store` |
| Writing the sheet again doesn't hide a problem | `Writing_the_sheet_again_does_not_make_a_problem_vanish` |
| An analyst can't change a reading to fit the device | `An_analyst_cannot_change_a_reading_to_fit_the_device` |
| An analyst can't settle a smudge on their own sheet | `An_analyst_cannot_settle_a_smudge_on_their_own_sheet` |
| A record that arrives after the signature becomes a problem | `A_record_that_arrives_after_the_signature_becomes_a_problem` |
| Nobody signs a sheet they haven't seen | `Nobody_signs_a_sheet_they_have_not_seen` |
| A guessed PIN locks the person out | `Guessing_a_pin_locks_the_person_out_and_leaves_a_trace` |

## Left out on purpose

The security gaps have their own list, in `SECURITY.md` at the top of the repo.

The demo has to start with one command, and run on a free host. Each item below adds real complexity and shows nothing new in a demo. **In production we would do all of them.**

| Left out | Why | In production |
|---|---|---|
| **A copy of the audit trail outside the database** | It needs a second system. Today, someone with the database password could rewrite the whole trail | The box signs the newest line every few minutes, and a copy goes to write-once storage |
| **A security chip for the box's key** | It is hardware. The key sits in a file | The key is made inside the chip and can't be copied |
| **Company sign-in** | It needs the customer's directory. A 4-digit PIN is for practice only | Microsoft Entra ID or similar, with a second factor |
| **HTTPS on your own computer** | Certificates make a one-command start fragile. The hosted demo does use HTTPS | HTTPS everywhere, and each box proves who it is |
| **Knowing who is at the bench** | It needs a badge reader | A badge signed into each record |
| **Pictures outside the database** | Sheets and photos sit in Postgres, so there is one thing to back up and reset | S3 or similar, with only the fingerprint in Postgres |
| **More than one server** | One is enough for a demo. Live updates are sent from its memory | Several servers, with Redis passing the live updates between them |
| **Faster signature checks** | Approving re-checks the box's whole log. Fine for thousands of records, slow for millions | A signed checkpoint each day |
| **Alerts and metrics** | Nobody is on call for a laptop | Alerts for a quiet box, a refused record or a wrong clock |
| **Careful releases** | Each push is tested on GitHub, then Render deploys it. There is no test site in between | A test site first, then a gradual release that can be undone |
| **Setting up the first person** | Only practice mode creates people | A setup step for the head of the lab |
| **Database calls that don't hold a thread** | Writes take turns anyway, and one lab writes a few times a minute | `async` all the way down |
| **Smaller pieces** | `Comparison` both gathers the facts and saves the result. The practice seeder ships inside the server | Split them, and keep the seeder out of the real build |
| **Browser tests** | The rules live on the server, where most tests are | Playwright for the main path |
| **Real handwriting** | We have no real sheets. The Claude reader is written and **has never been run** | Measure both readers on hundreds of real sheets |
| **Formal validation** | It takes months, and a customer | The test records an inspector expects |

## Choices a reviewer may question

**Why Postgres, with one writer at a time?** The audit trail is a chain, so its lines must be added one after another. Each write takes a Postgres advisory lock that ends with the transaction. `Many_writers_at_once_keep_the_audit_chain_in_one_line` fails without it. One lab writes a few times a minute, so the wait is nothing. With hundreds of labs, I'd use one lock and one chain for each lab.

**Why does the hosted demo run the bench box beside the server?** A visitor has no box on their desk. The server passes on their clicks, but only from someone signed in. In a lab it is a separate computer, and the screen talks to it directly.

**Why not trust the number on a sticker?** Anyone can print a sticker. The server reads only its code, then takes the number from the signed record.

**Why does one changed record block every approval from that box?** If one was changed, the others need a reason to be trusted. A real lab would need a signed way to accept the damage and carry on. That isn't built.

**Why does the box stop if its memory is damaged?** If it guessed where it was, it might use a number twice. Stopping is safer.

## Check it

```powershell
dotnet test
```

Docker has to be running, because the tests start a real Postgres.
