# Security

**This is a public practice demo with made-up data. It is not a production system.** Everything below is split into what is protected, what is left open on purpose, and what production would need.

The last review was on 17 December 2026. It was our own: reading all the code, scanning the packages and the git history, and trying the attacks below on our own sites. **No outside company has tested it.**

## How it is hosted

```
Visitor ──HTTPS──> Vercel        the front page: plain files, no data
Visitor ──HTTPS──> Render        Countersign: server + practice bench box, one container
                     └──TLS──>   Neon Postgres (the certificate is checked)
Visitor ──HTTPS──> Render        Relay and Coldpass: one container each, SQLite, no real data
```

Secrets are the database address and the practice box's key. They are set in Render and are not in this repo.

## What is protected

| Attack | What stops it | Test |
|---|---|---|
| Acting without signing in | Every address needs a session, except the few listed below | `On_a_hosted_site_a_stranger_cannot_press_the_boxes_buttons` |
| Doing more than your role allows | The server checks roles. The screens decide nothing | `ServerTests`, `DishonestyTests` |
| Guessing a PIN | Five wrong PINs lock the person for five minutes. 20 sign-ins a minute for each address | `Guessing_a_pin_locks_the_person_out_and_leaves_a_trace` |
| Faking your address to get more guesses | Only the header our host writes itself is trusted | `A_made_up_address_does_not_buy_more_guesses` |
| Sending made-up device records | Each record needs the box's signature, the next number, and a link to the last one | `Unsigned_records_cannot_fill_the_audit_trail` |
| Changing a stored record | The signature no longer fits, and nothing from that box can be approved | `DishonestyTests` |
| Deleting a sample's records | The sample is checked again at the moment of signing | `A_sample_whose_records_were_all_removed_cannot_be_approved` |
| An analyst fitting the paper to the device | Nobody settles, decides or signs their own test | `An_analyst_cannot_settle_a_smudge_on_their_own_sheet` |
| A small file that unpacks into gigabytes | The size is read before the picture is opened | `A_small_file_that_unpacks_into_a_huge_picture_is_never_opened` |
| Flooding | Limits on request size, changes a minute, orders, and total sheet pictures | `One_visitor_cannot_fill_the_lab_or_its_list_of_tests_for_good` |
| SQL injection | Values are always sent as parameters | |
| Scripts in the page, or our page inside another | React escapes text. A strict content security policy. No framing | |
| Another website pressing our buttons | Countersign has no cookies. Relay, Coldpass and the box refuse requests from other sites | |
| A stolen copy of the database | Session tokens are stored only as hashes. PINs are slow hashes, but a 4-digit PIN can still be worked out | |

**Open without signing in:** the health check, the list of practice people, signing in, a box joining with a one-time code, a box delivering signed records, where a box's log ends, and the scale's display.

## Left open on purpose, because this is a demo

| What | Why | In production |
|---|---|---|
| **Everybody's PIN is 1234, and any visitor can reset the lab or tamper with a record** | Trying to cheat is the point of the demo. Practice mode is off unless it is switched on | Practice mode stays off, and those addresses don't exist |
| **Relay and Coldpass have no sign-in** | They are simulations with nothing to protect | The same sign-in as Countersign |
| **All visitors share one lab and one box** | One free server | A separate lab, database and key for each customer |
| **Any visitor can lock a practice person for five minutes** | The other side of locking out PIN guessers | Company sign-in with a second factor, so there is no PIN to guess |
| **The practice box signs whatever picture it is given** | There is no camera. Without practice mode this doesn't exist | The box takes the picture itself. **That part isn't written** |

## Known gaps

These are real. We chose not to close them for a demo.

| Gap | Effect | In production |
|---|---|---|
| **The audit trail has no copy outside the database** | Someone with the database password could rewrite all of it | The newest line is signed and copied to write-once storage |
| **The app uses one database account that can do everything** | A hole in the app would open the whole database | One account that can only add to the audit trail, and another for changes to the tables |
| **The box's "last seen" time isn't signed** | A stranger could make an unplugged box look alive. It can't add records | The box signs its hello |
| **The practice box's key is a setting, not in a chip** | Whoever runs the server could sign as the box | The key is made in a chip inside the box, and never leaves it |
| **Two copies overlap for a moment at each release** | Both hold the practice box's key, so a record signed in that moment could clash. The server refuses the second one, and a reset clears it | One real box, with one key |
| **A determined visitor could still fill the free database with box photos, or keep the small server busy** | The demo would stop until a reset | Pictures in separate storage, limits for each customer, and protection from floods |
| **The live link sends its token in the address** | Browsers can't send it any other way. It could appear in a host's log, and ends after 12 hours | A one-time ticket for each connection |
| **No alerts, backups we have tested, or outside penetration test** | Nobody would notice an attack quickly | All three, before the first real record |
| **Build tools are pinned by version, not by fingerprint** | A tampered release could get in | Pinned by fingerprint, signed images, and a scan of each image |

## Report a problem

Open an issue in this repo. There is no real data here to leak.
