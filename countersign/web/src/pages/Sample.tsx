import { ArrowLeft, FlaskConical, Printer, Unplug } from 'lucide-react'
import { motion } from 'motion/react'
import { useEffect, useState } from 'react'
import { Link, useParams } from 'react-router-dom'
import { type BenchBox, queries, Refused, refsIn, type SampleFull, send, useGet, useMe, usePicture, when, onDay } from '../api'
import { Button, Dialog, LinkButton, Loading, Page, SignDialog, StatusPill, useToast } from '../ui'
import { HandOver } from '../HandOver'
import { num } from '../api'
import { People, Row } from './sample/Compare'
import { EveryReading } from './sample/EveryReading'
import { Problems } from './sample/Problems'
import { Unsure } from './sample/Unsure'

export default function Sample() {
  const { id = '' } = useParams()
  const { data: d, error } = useGet<SampleFull>(`/samples/${id}`)
  const me = useMe()
  const sheetUrl = usePicture(d?.sheet && `/sheets/${d.sheet.id}/image`)
  const [hover, setHover] = useState<string | null>(null)
  const [old, setOld] = useState<number | null>(null)
  const [sign, setSign] = useState<'approve' | 'reject' | null>(null)
  const say = useToast()
  if (error && !(error instanceof Refused && error.status === 404)) return <Loading error={error} />
  if (error)
    return (
      <Page title="Test not found" lead={error.message}>
        <Link to="/samples" className="text-pen underline">
          All tests
        </Link>
      </Page>
    )
  if (!d) return <Loading />

  const { sample, method, findings, entries } = d
  // Printing a sticker is a record too, shown beside the reading it belongs to.
  const events = d.events.filter((e) => e.type !== 'label'),
    prints = d.events.filter((e) => e.type === 'label')
  const canSign = me?.role !== 'analyst'
  const confirmed = findings.some((f) => f.status === 'confirmed')
  const unsure = entries.filter((e) => e.needsPerson)
  const decide = async (note: string, pin: string) => {
    await send('POST', `/samples/${id}/decide`, { yes: sign === 'approve', note, pin, sheetId: d.sheet?.id, seen: d.events.length })
    await queries.invalidateQueries()
    say(sign === 'approve' ? `${id} approved and signed.` : `${id} rejected.`)
  }

  return (
    <Page
      title={
        <span className="flex flex-wrap items-center gap-3">
          <Link
            to="/samples"
            aria-label="All tests"
            className="-my-1 -ml-2 grid size-10 place-items-center rounded-lg text-soft hover:bg-ink/6"
          >
            <ArrowLeft size={22} />
          </Link>
          {id}
          <StatusPill status={sample.status} />
        </span>
      }
      lead={`${method.name}. ${sample.product}, ${sample.batch}. ${method.plain}`}
      actions={
        <>
          {(d.sheet || sample.finishedAt) && (
            <Button look="ghost" onClick={() => print()}>
              <Printer size={16} />
              Print the record
            </Button>
          )}
          {(sample.onPaper ? ['waiting', 'testing', 'confirm', 'review'] : ['waiting', 'testing']).includes(sample.status) && (
            <LinkButton to={`/bench/${id}`} look="plain">
              <FlaskConical size={16} />
              Open on the bench
            </LinkButton>
          )}
          {sample.status === 'ready' && canSign && (
            <>
              <Button look="plain" onClick={() => setSign('reject')}>
                Reject
              </Button>
              <Button onClick={() => setSign('approve')}>Approve and sign</Button>
            </>
          )}
        </>
      }
    >
      {sample.decidedBy && (
        <p className={`mb-5 rounded-xl px-4 py-3 ${sample.status === 'approved' ? 'bg-ok-bg text-[#0c5941]' : 'bg-ink text-white'}`}>
          <b className="font-medium">{sample.decidedBy}</b> {sample.status} this {onDay(sample.decidedAt!)}. {sample.decisionNote}
        </p>
      )}
      {!canSign && sample.status === 'review' && (
        <HandOver className="mb-5">
          a quality officer decides whether{' '}
          {findings.filter((f) => f.status === 'open').length === 1 ? 'this problem is' : 'these problems are'} real.
        </HandOver>
      )}
      {!canSign && sample.status === 'ready' && <HandOver className="mb-5">a quality officer approves or rejects this test.</HandOver>}
      {findings.some((f) => f.status === 'open' && (f.rule === 'NO_PROOF' || f.title === "The sticker's record hasn't arrived")) && (
        <QuietBox ids={[...new Set(events.map((e) => e.boxId))]} />
      )}
      {unsure.length > 0 && d.analyst === me?.name && (
        <HandOver className="mb-5">you did this test, so someone else has to say what the unclear entry shows.</HandOver>
      )}
      {unsure.length > 0 && d.analyst !== me?.name && (
        <Unsure id={id} entries={unsure} method={method} url={sheetUrl} reader={d.sheet!.reader} />
      )}

      <div className="grid grid-cols-[minmax(0,1fr)] gap-6 xl:grid-cols-[minmax(0,1fr)_392px]">
        {d.direct ? (
          <section aria-label="Every reading" className="min-w-0 space-y-5">
            <Result d={d} />
            <div className="card overflow-hidden">
              <h2 className="border-b border-line px-5 py-4 text-lg font-semibold">Every reading</h2>
              <EveryReading d={d} flagged={new Set(findings.filter((f) => f.status === 'open').flatMap((f) => [...refsIn(f)]))} />
            </div>
          </section>
        ) : (
          <section aria-label="Paper against devices" className="min-w-0 overflow-x-auto">
            <div className="mb-2 grid grid-cols-[1fr_64px_1fr] text-sm font-medium">
              <span className="text-pen">On paper</span>
              <span />
              <span>From the machine</span>
            </div>
            {!d.sheet && events.length === 0 ? (
              <div className="card px-6 py-14 text-center text-soft">Nothing has happened yet. The analyst starts it on the bench.</div>
            ) : (
              <div className="space-y-3">
                {method.steps.map((s, i) => (
                  <Row
                    key={s.key}
                    {...{
                      stepKey: s.key,
                      label: s.label,
                      method,
                      entries,
                      events,
                      prints,
                      stickers: d.stickers ?? [],
                      findings,
                      url: sheetUrl,
                      setHover,
                      hasSheet: !!d.sheet,
                      waiting: unsure.length > 0,
                      at: i,
                    }}
                  />
                ))}
                <People {...{ method, entries, findings, url: sheetUrl, setHover, hasSheet: !!d.sheet }} />
              </div>
            )}
          </section>
        )}

        <aside className="min-w-0 space-y-5">
          <Problems
            findings={findings}
            status={sample.status}
            hasSheet={!!d.sheet}
            direct={!!d.direct}
            finished={!!sample.finishedAt}
            canDecide={canSign}
          />
          {d.sheet && (
            <section className="card p-4">
              <div className="mb-3 flex items-baseline justify-between">
                <h2 className="text-lg font-semibold">The sheet</h2>
                <span className="text-[13px] text-faint">
                  {d.sheet.reader}, {d.sheet.readMs < 1000 ? `${d.sheet.readMs} ms` : `${(d.sheet.readMs / 1000).toFixed(1)} s`}
                </span>
              </div>
              <div className="relative overflow-hidden rounded-md border border-paper-line">
                {sheetUrl && <img src={sheetUrl} alt={`Handwritten lab sheet for ${id}`} className="w-full" />}
                {entries.map(
                  (e) =>
                    e.box &&
                    (hover === e.key || findings.some((f) => f.field === e.key && f.status !== 'cleared')) && (
                      <motion.span
                        key={e.key}
                        layout
                        initial={{ opacity: 0 }}
                        animate={{ opacity: 1 }}
                        className={`absolute rounded border-2 ${findings.some((f) => f.field === e.key && f.status !== 'cleared') ? 'border-bad bg-bad/10' : 'border-pen bg-pen/10'}`}
                        style={{
                          left: `${e.box.x * 100}%`,
                          top: `${e.box.y * 100}%`,
                          width: `${e.box.w * 100}%`,
                          height: `${e.box.h * 100}%`,
                        }}
                      />
                    ),
                )}
              </div>
              <p className="mt-2 text-[13px] text-faint">
                Added by {d.sheet.uploadedBy}, {when(d.sheet.uploadedAt)}
              </p>
              {d.earlierSheets.length > 0 && (
                <div className="no-print mt-3 border-t border-line pt-3">
                  <p className="text-sm font-medium">Earlier sheets, kept</p>
                  {d.earlierSheets.map((s) => (
                    <button key={s.id} onClick={() => setOld(s.id)} className="mt-1 block text-sm text-pen hover:underline">
                      From {s.uploadedBy}, {when(s.uploadedAt)}
                    </button>
                  ))}
                </div>
              )}
            </section>
          )}
          <section className="card p-4">
            <h2 className="mb-3 text-lg font-semibold">What happened</h2>
            <ol className="relative space-y-3 border-l border-line pl-4">
              {d.history.map((h) => (
                <li key={h.seq} className="relative text-sm">
                  <span className="absolute top-1.5 -left-[20.5px] size-2 rounded-full bg-ink" />
                  <span className="font-medium">{h.action}</span>{' '}
                  <span className="text-faint">
                    {h.actor}, {when(h.at)}
                  </span>
                  <span className="block text-soft">{h.detail}</span>
                </li>
              ))}
              {d.history.length === 0 && <li className="text-sm text-soft">Nothing yet.</li>}
            </ol>
          </section>
        </aside>
      </div>
      <Dialog open={old !== null} title="An earlier sheet" onClose={() => setOld(null)}>
        <OldSheet id={old} />
      </Dialog>
      <SignDialog
        open={sign !== null}
        title={sign === 'approve' ? `Approve ${id}` : `Reject ${id}`}
        yes={sign === 'approve' ? 'Sign approval' : 'Sign rejection'}
        look={sign === 'reject' ? 'bad' : 'main'}
        needNote={sign === 'reject' || confirmed}
        noteLabel={confirmed && sign === 'approve' ? 'Why this can still be approved' : 'Note'}
        onSign={decide}
        onClose={() => setSign(null)}
      />
    </Page>
  )
}

/** What the test came to, worked out from the readings that count. */
function Result({ d }: { d: SampleFull }) {
  const { result, passes, missing } = d.direct!
  const doubted = d.findings.some((f) => f.severity === 'critical' && ['open', 'confirmed'].includes(f.status))
  const field = d.method.fields.find((f) => f.key === d.method.resultField)!
  return (
    <div className="card flex flex-wrap items-center justify-between gap-x-8 gap-y-3 p-5">
      <div>
        {result === undefined || result === null ? (
          <p className="text-lg text-soft">
            {missing.length === 0
              ? "The result can't be worked out from these readings."
              : `${missing.length === 1 ? 'One reading is' : `${missing.length} readings are`} still missing, so there is no result yet.`}
          </p>
        ) : (
          <p className="flex flex-wrap items-baseline gap-x-3">
            <span className="font-display text-4xl font-semibold tracking-tight">{num(result, field.decimals)}</span>
            <span className="text-lg text-soft">{d.method.resultUnit}</span>
            {/* A good number with a serious problem behind it must not look like good news. */}
            <span
              className={`rounded-full px-3 py-0.5 text-sm font-medium ${!passes ? 'bg-bad-bg text-bad' : doubted ? 'bg-warn-bg text-warn' : 'bg-ok-bg text-ok'}`}
            >
              {!passes ? 'Outside the limit' : doubted ? 'Within the limit, but see the problems' : 'Within the limit'}
            </span>
          </p>
        )}
        <p className="mt-1 text-sm text-soft">
          The limit is {d.method.limit}.{d.method.formula && ` Worked out as ${d.method.formula}.`}
        </p>
      </div>
      <p className="text-sm text-soft">
        {d.sample.finishedBy ? `${d.sample.finishedBy} signed it ${onDay(d.sample.finishedAt!)}` : `${d.analyst} is still working on it`}
      </p>
    </div>
  )
}

function OldSheet({ id }: { id: number | null }) {
  const url = usePicture(id !== null ? `/sheets/${id}/image` : null)
  return url ? (
    <img src={url} alt="The sheet that was handed in before" className="w-full rounded-md border border-paper-line" />
  ) : (
    <Loading />
  )
}

/** A missing record may only be late. This says so when the box has gone quiet. */
function QuietBox({ ids }: { ids: string[] }) {
  const { data: boxes, dataUpdatedAt } = useGet<BenchBox[]>('/boxes')
  useEffect(() => {
    const t = setInterval(() => queries.invalidateQueries({ queryKey: ['/boxes'] }), 4000)
    return () => clearInterval(t)
  }, [])
  const quiet = boxes?.find((b) => ids.includes(b.id) && b.lastSeen && dataUpdatedAt - b.lastSeen > 12_000)
  if (!quiet) return null
  return (
    <p className="mb-5 flex items-center gap-2.5 rounded-xl bg-warn-bg px-4 py-3 text-[#5d4310]">
      <Unplug size={18} className="shrink-0" />
      {quiet.name} was last heard from {onDay(quiet.lastSeen!)}. Missing records may still be on their way, so wait before you decide.
    </p>
  )
}
