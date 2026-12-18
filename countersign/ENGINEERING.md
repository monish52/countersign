# Engineering notes

For people who will read the code. For what Countersign does and how to run it, see [README.md](README.md).

## The structure

The box records, the rules check, and a person decides. Each is a separate piece of code.

| Folder | Job | Start reading at |
|---|---|---|
| `Countersign.Core` | Rules and signatures. No database, no web, no AI | `DirectChecker.cs`, and `Checker.cs` for paper |
| `Countersign.Box` | Runs on the bench, and must work without the server | `Machines.cs`, then `BoxState.cs` |
| `Countersign.Server` | `Endpoints` take requests, `Intake` accepts records from a box, `Readings` holds what an analyst may do, `Lab` holds the decisions | `Readings.cs` |
| `Countersign.Imaging` | Reads pictures | `Display.cs`, `Plate.cs` |
| `web` | The screens. They decide nothing | `pages/bench/Direct.tsx` |

## Promises, and the test for each

All of these are in `tests/Countersign.Tests`.

### A reading reaches the server once, as the machine gave it

| Promise | Test |
|---|---|
| A steady number from a port is signed with nobody pressing anything | `A_port_machine_signs_a_reading_by_itself_once_it_is_steady` |
| A display is signed as soon as the camera reads it | `A_display_is_signed_as_soon_as_the_camera_reads_it` |
| A screen that lost the bench can't put its reading on another test | `A_page_that_lost_the_bench_cannot_put_its_reading_on_another_test` |
| A line the box doesn't understand is never guessed at | `A_line_the_box_does_not_understand_is_shown_and_never_guessed_at` |
| A results file is copied before the next one replaces it | `A_results_file_is_copied_before_the_next_one_replaces_it` |
| A half-written file is left until it is whole | `Half_a_file_is_left_until_it_is_whole` |
| Readings taken offline arrive later, in order | `Readings_taken_with_the_network_down_arrive_later_in_order` |
| A saved record survives a power cut | `Work_done_offline_survives_a_power_cut_and_arrives_later` |
| A lost answer doesn't lose or double a record | `A_lost_answer_does_not_lose_or_double_a_record` |
| The box never signs a name the server couldn't store | `The_box_never_signs_a_name_the_server_could_not_store` |

### A reading that was left out stays in view

| Promise | Test |
|---|---|
| "Not used" needs a reason, and changes nothing the box signed | `Not_using_a_reading_needs_a_reason_and_changes_nothing_the_box_signed` |
| A reading left out with no reason goes to the officer | `A_reading_left_out_in_silence_goes_to_the_officer` |
| A reason never hides a reading that would have failed | `A_reason_never_hides_a_reading_that_would_have_failed` |
| A reading that fits no step is still reported | `A_reading_that_fits_no_step_is_never_lost` |
| Nobody can type over a machine's number | `A_number_can_be_typed_only_where_no_machine_spoke` |
| A typed number counts, and is marked as unproven | `A_typed_number_counts_but_is_marked_as_unproven` |
| A typed number stays a problem if the machine answers later | `A_typed_number_stays_a_problem_when_the_machine_answers_later` |
| A reading that belongs to no test is on the overview | `A_reading_that_belongs_to_no_test_is_shown_to_everybody` |
| A test whose result can't be worked out is a critical problem | `A_test_whose_result_cannot_be_worked_out_is_never_quiet` |

### A plate is followed from label to photo

| Promise | Test |
|---|---|
| A count for a plate nobody collected is caught | `A_count_for_a_plate_nobody_collected_is_caught` |
| A labelled plate not collected within a day is on the overview | `A_plate_that_never_came_back_is_on_the_dashboard_until_somebody_collects_it` |
| A plate counted before 48 hours is caught | `A_plate_counted_before_two_days_is_too_soon` |
| One temperature outside 30 to 35 °C is enough for a warning | `One_bad_temperature_is_enough` |
| An incubator that said nothing, or went silent for half a day, is reported | `An_incubator_that_said_nothing_is_reported`, `An_incubator_that_was_silent_for_half_a_day_was_not_watching` |
| Scanning the plate in again after the count hides nothing | `Scanning_the_plate_in_again_after_the_count_hides_nothing` |
| An honest plate raises nothing | `An_honest_plate_raises_nothing` |

### Signatures hold

| Promise | Test |
|---|---|
| A test with a step missing can't be signed | `A_test_with_a_step_missing_cannot_be_finished` |
| Nothing changes after the analyst signs | `Nothing_can_change_after_the_analyst_signs` |
| A reading that arrives after signing never replaces the signed result, and goes to the officer | `A_reading_that_arrives_after_the_analyst_signed_reopens_the_question` |
| Neither the analyst nor the officer can sign past a reading they haven't seen | `The_analyst_cannot_sign_past_a_reading_they_have_not_seen`, `The_officer_cannot_sign_past_a_reading_they_have_not_seen` |
| The person who did the test can't decide its problems | `The_person_who_did_the_test_cannot_decide_its_problems` |
| A changed or deleted record is noticed | `Editing_a_number_is_noticed_even_if_the_hash_is_fixed_up`, `Deleting_a_record_is_noticed` |
| Deleting the evidence keeps the problem and blocks approval | `Deleting_the_evidence_keeps_the_problem_and_blocks_every_approval` |
| A guessed PIN locks the person out for five minutes | `Guessing_a_pin_locks_the_person_out_and_leaves_a_trace` |

### Paper, for labs that still use it

| Promise | Test |
|---|---|
| Writing the sheet again doesn't hide a problem | `Writing_the_sheet_again_does_not_make_a_problem_vanish` |
| An analyst can't change an entry to fit the machine | `An_analyst_cannot_change_a_reading_to_fit_the_device` |
| A sticker left off, made at home or borrowed is caught | `A_sticker_left_off_made_at_home_or_borrowed_is_caught` |
| Nobody signs a sheet they haven't seen | `Nobody_signs_a_sheet_they_have_not_seen` |
| Testing the batch again under a new number shows the first test | `Testing_the_batch_again_under_a_new_code_shows_the_first_test` |

## How a new machine is added

We promise only the machines in the list. Two models of one machine can send different text, so each model has to be tried.

Through a port:

1. Add a line to `MachineList.cs`: its code, its name, the way in and what it gives.
2. Write one small function in `Formats`, in the box's `Machines.cs`. It turns a line of the machine's text into a reading, or returns nothing.
3. Add the machine in the box's `Program.cs`: `AddPort("PH-02", new SerialLink("COM4"), Formats.YourFunction)`. `SerialLink` expects 9600 baud and 8-N-1.
4. Add a test with real text copied from the machine.

The scale is already wired for this. Start the box with `--ScalePort COM3` and it listens to a real scale that uses the MT-SICS format. Nobody has tried it on one yet.

From files: the same steps, with `AddFolder`. Today the box watches a folder inside its data folder for `.csv` files in our own layout, so a real machine needs its folder and layout added.

By camera: the display reader knows one style of display. A new style means training it again with `tools/Countersign.Train`.

A new kind of test is data in `TestMethod.cs`: its steps, its limit and its sum. A new kind of reading also needs a new panel on the bench screen.

## Left out on purpose

The demo has to start with one command and run on a free host. Each item below is real work that shows nothing new in a demo. Production would need all of them. Security gaps are in [SECURITY.md](../SECURITY.md#known-gaps).

| Left out | Why | In production |
|---|---|---|
| A real machine, scanner, printer or camera | We don't have them | Each model tried and written down, and the box takes its own pictures |
| A copy of the audit trail outside the database | It needs a second system | The box signs the newest line every few minutes, and a copy goes to write-once storage |
| A security chip for the box's key | It is hardware. The key sits in a file | The key is made inside the chip |
| Knowing who is at the bench | It needs a badge reader. A scan shows the plate was there, not who held it | A badge, signed into each record |
| Setting up machines on a screen | One lab, one fixed list | The head of the lab picks a machine and its port |
| Company sign-in | It needs the customer's directory. The 4-digit PIN is for practice | Microsoft Entra ID or similar, with a second factor |
| HTTPS on your own computer | Certificates make a one-command start fragile. The hosted demo uses HTTPS | HTTPS everywhere, and each box proves who it is |
| Pictures and files outside the database | One thing to back up and reset | S3 or similar, with only the fingerprint in Postgres |
| More than one server | Live updates are sent from one server's memory | Several, with Redis passing the live updates |
| Faster signature checks | Approving checks the box's whole log again. Fine for thousands of records, slow for millions | A signed checkpoint each day |
| Alerts and metrics | Nobody is on call for a demo | Alerts for a quiet box, a quiet machine, a refused record or a wrong clock |
| Careful releases | Each push is tested on GitHub, then Render deploys it | A test site first, then a gradual release that can be undone |
| Setting up the first person | Only practice mode creates people | A setup step for the head of the lab |
| Database calls that don't hold a thread | Writes take turns anyway, and one lab writes a few times a minute | `async` all the way down |
| Smaller pieces | `Comparison` both gathers the facts and saves the result, and the practice lab ships inside the server | Split them, and keep the practice lab out of the real build |
| Real handwriting | We have no real sheets. The Claude reader has never been run | Both readers measured on hundreds of real sheets |
| Formal validation | It takes months, and a customer | The test records an inspector expects |

## Choices a reviewer may question

| Question | Answer |
|---|---|
| Why can an analyst sign without explaining a reading? | A forced answer may not be a true one. The test goes to the quality officer as a critical problem, marked "No reason given" |
| Why allow a typed number at all? | Machines break. The number is marked "Typed by hand" and the officer is asked to look. It can't replace a machine's number. If the machine answers before the analyst signs, its number counts and the typed one is still reported |
| What if the left-out reading would have failed? | The software works out the test again with it. If the result is outside the limit, the problem stays critical, whatever the reason says |
| Why Postgres, with one writer at a time? | The audit trail is a chain, so lines go in one after another. Each write takes a Postgres advisory lock that ends with the transaction (`Many_writers_at_once_keep_the_audit_chain_in_one_line`). One lab writes a few times a minute. With hundreds of labs, I'd use one lock and one chain per lab |
| Why does the hosted demo run the box beside the server? | A visitor has no box on their desk. The server passes on clicks only from someone signed in. In a lab the box is a separate computer, and the screen talks to it directly |
| Why does one changed record block every approval from that box? | If one was changed, the others need a reason to be trusted. A signed way to accept the damage and carry on isn't built |
| Why does the box stop if its memory is damaged? | If it guessed where it was, it might use a number twice |
| Why round a result before it meets the limit? | Drug tests are usually reported that way. So 10.4 spots shows as 10 and passes "no more than 10" |
| Why sign a display reading before anyone agrees with it? | Otherwise a bad number could be photographed again until a better one came. The box signs first, then the analyst says "Yes" or "No, the camera misread it", and the officer sees the photo. A photo with no readable number leaves no record |
| What if two people use one box? | The last screen to open a step has the bench, and the other screen is told. Each screen picks a random word, so the box can name the screen without naming a test. The practice pH meter and air sampler refuse a screen that has lost the bench |
| How does a guided tour always find its tests? | The practice lab keeps one flag in the database: has a person worked here since it was set up? A new tour offers to put a used lab back to the start, and leaves an untouched one alone. Setting the lab up again writes over the practice people and keeps their sessions, so nobody else is signed out. A machine's own readings, such as the incubator's hourly temperature, don't count as work. Test: `The_lab_is_fresh_until_a_person_works_in_it_and_fresh_again_after_it_is_set_up_again` |

## Check it

```powershell
dotnet test
```

212 tests. Docker has to be running, because they start a real Postgres. The 28 browser tests run separately, with `npm run e2e` in `web`, against an app that is already running.
