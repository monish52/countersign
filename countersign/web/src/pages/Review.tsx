import { ArrowRight, Check, Sparkles, X } from 'lucide-react'
import { AnimatePresence, motion } from 'motion/react'
import { useEffect, useRef, useState } from 'react'
import { Link, useNavigate, useSearchParams } from 'react-router-dom'
import { type FindingLine, get, queries, refOf, refsIn, type SampleFull, send, useGet, useMe, usePicture, onDay } from '../api'
import { HandOver } from '../HandOver'
import { Button, Empty, Loading, Page, Readout, SeverityPill, SheetCrop, SignDialog, needsText, useToast } from '../ui'
import { EveryReading } from './sample/EveryReading'

const tabs = [
  ['open', 'To decide'],
  ['confirmed', 'Confirmed'],
  ['cleared', 'Cleared'],
] as const

export default function Review() {
  const [params, setParams] = useSearchParams()
  const tab = params.get('tab') ?? 'open'
  const { data: all, error } = useGet<FindingLine[]>('/findings')
  const list = (all ?? []).filter((f) => f.status === tab)
  // Found among all of them, not just this tab: if somebody else decides it meanwhile, it stays in view and says so.
  const picked = all?.find((f) => String(f.id) === params.get('id')) ?? list[0]
  const detail = useRef<HTMLDivElement>(null)
  const pick = (id: number) => setParams({ tab, id: String(id) }, { replace: true })
  // The first one is held by its number, so a new problem arriving above it doesn't take its place.
  useEffect(() => {
    if (picked && String(picked.id) !== params.get('id')) pick(picked.id)
  })

  useEffect(() => {
    const key = (e: KeyboardEvent) => {
      if ((e.target as HTMLElement).closest('input, textarea, dialog') || !picked) return
      const i = list.findIndex((f) => f.id === picked.id)
      if (e.key === 'j' && list[i + 1]) pick(list[i + 1].id)
      if (e.key === 'k' && list[i - 1]) pick(list[i - 1].id)
    }
    addEventListener('keydown', key)
    return () => removeEventListener('keydown', key)
  })
  if (!all) return <Loading error={error} />

  return (
    <Page title="Problems" lead="The software finds them. A quality officer decides, and signs.">
      <div role="tablist" className="mb-4 flex gap-1 border-b border-line">
        {tabs.map(([k, t]) => (
          <button
            key={k}
            role="tab"
            aria-selected={tab === k}
            onClick={() => setParams({ tab: k })}
            className={`relative px-4 py-2.5 text-[15px] max-sm:px-2 ${tab === k ? 'font-medium' : 'text-soft hover:text-ink'}`}
          >
            {t} <span className="text-faint">{all.filter((f) => f.status === k).length}</span>
            {tab === k && <motion.span layoutId="tab" className="absolute inset-x-2 -bottom-px h-0.5 rounded-full bg-ink" />}
          </button>
        ))}
      </div>
      {!picked ? (
        <Empty title={tab === 'open' ? 'Nothing to decide' : 'Nothing here yet'}>
          {tab === 'open' && (
            <>
              Every problem has a decision. Make a new one on the{' '}
              <Link to="/bench" className="text-pen underline">
                bench
              </Link>
              .
            </>
          )}
        </Empty>
      ) : (
        <div className="grid items-start gap-6 lg:grid-cols-[330px_minmax(0,1fr)]">
          <ul className="space-y-2 lg:sticky lg:top-6 lg:max-h-[calc(100dvh-180px)] lg:overflow-y-auto lg:pr-1">
            <AnimatePresence initial={false}>
              {list.map((f) => (
                <motion.li key={f.id} layout exit={{ opacity: 0, x: -30 }}>
                  <button
                    onClick={() => {
                      pick(f.id)
                      // On a narrow screen the problem opens below the whole list, out of sight.
                      if (innerWidth < 1024) detail.current?.scrollIntoView({ block: 'start' })
                    }}
                    aria-current={f.id === picked.id}
                    className={`w-full rounded-xl border px-4 py-3 text-left transition-colors ${f.id === picked.id ? 'border-ink bg-white' : 'border-line bg-card hover:border-ink/40'}`}
                  >
                    <span className="mb-1.5 flex items-center justify-between">
                      <SeverityPill severity={f.severity} />
                      <span className="font-mono text-[13px] text-faint">{f.sampleId}</span>
                    </span>
                    <span className="block leading-snug font-medium">{f.title}</span>
                    <span className="text-sm text-soft">{f.product}</span>
                  </button>
                </motion.li>
              ))}
            </AnimatePresence>
          </ul>
          <div ref={detail} className="min-w-0 scroll-mt-4">
            <Detail key={picked.id} f={picked} onDecided={() => setParams({ tab }, { replace: true })} />
          </div>
        </div>
      )}
    </Page>
  )
}

function Detail({ f, onDecided }: { f: FindingLine; onDecided: () => void }) {
  const { data: d } = useGet<SampleFull>(`/samples/${f.sampleId}`)
  const url = usePicture(d?.sheet && `/sheets/${d.sheet.id}/image`)
  const me = useMe()
  const [ask, setAsk] = useState<'yes' | 'no' | null>(null)
  const [draft, setDraft] = useState<{ writer: string; text: string } | null>(null)
  const [drafting, setDrafting] = useState(false)
  const go = useNavigate()
  const say = useToast()
  const refs = refsIn(d?.findings.find((x) => x.id === f.id))
  const events = d?.events.filter((e) => refs.has(refOf(e))) ?? []
  const entry = d?.entries.find((e) => e.key === f.field)
  const field = d?.method.fields.find((x) => x.key === f.field)
  const decimals =
    field?.kind === 'time' ? d?.method.fields.find((x) => x.step === f.step && x.kind === 'number')?.decimals : field?.decimals
  const canDecide = me?.role !== 'analyst'

  const write = async () => {
    setDrafting(true)
    try {
      setDraft(await send('POST', `/findings/${f.id}/draft`))
    } catch (e) {
      say((e as Error).message, true)
    } finally {
      setDrafting(false)
    }
  }
  const decide = async (note: string, pin: string) => {
    await send('POST', `/findings/${f.id}/decide`, { yes: ask === 'yes', note, pin })
    const { sample } = await get<SampleFull>(`/samples/${f.sampleId}`)
    await queries.invalidateQueries()
    // That was the sample's last open problem, so the next thing to do is sign the sample itself.
    if (sample.status === 'ready') {
      say(`Every problem on ${sample.id} is decided. Now approve or reject it.`)
      go(`/samples/${sample.id}`)
      return
    }
    say(ask === 'yes' ? 'Problem confirmed and signed.' : 'Problem cleared, with your reason on record.')
    onDecided()
  }

  return (
    <motion.article initial={{ opacity: 0 }} animate={{ opacity: 1 }} className="card overflow-hidden">
      <div className="p-6 pb-5">
        <div className="mb-2 flex flex-wrap items-center gap-2">
          <SeverityPill severity={f.severity} />
          {!d?.direct && <span className="text-sm text-soft">{needsText[f.needs]}</span>}
        </div>
        <h2 className="text-2xl font-semibold">{f.title}</h2>
        <p className="mt-1 max-w-[64ch] text-soft">{f.detail}</p>
      </div>
      {d?.direct ? (
        <div className="border-y border-line">
          <EveryReading d={d} step={f.step} flagged={refs} />
        </div>
      ) : (
        <div className="grid border-y border-line md:grid-cols-2">
          <div className="bg-paper p-6">
            <h3 className="mb-3 font-sans text-sm font-medium tracking-normal text-pen">On paper</h3>
            {entry?.box && (
              <motion.div initial={{ opacity: 0, rotate: -1 }} animate={{ opacity: 1, rotate: 0 }}>
                <SheetCrop url={url} box={entry.box} height={78} className="rounded border border-paper-line" />
              </motion.div>
            )}
            <p className="mt-3 font-mono text-xl text-ink">{f.paper ?? 'Nothing to show'}</p>
            <p className="text-sm text-[#6a6347]">
              {field?.label}
              {d && `, written by ${d.analyst}`}
            </p>
          </div>
          <div className="bg-[#22332d] p-6">
            <h3 className="mb-3 font-sans text-sm font-medium tracking-normal text-digit">From the machine</h3>
            {events.length ? (
              <div className="space-y-3">
                {events.map((e) => (
                  <Readout key={refOf(e)} event={e} decimals={decimals ?? 2} />
                ))}
              </div>
            ) : (
              <p className="rounded-xl border-2 border-dashed border-glass-line px-4 py-6 text-[#cfdad5]">
                {f.device && f.rule === 'OTHER_TEST'
                  ? f.device
                  : f.needs === 'paper'
                    ? 'No machine is needed for this one. The sheet shows it.'
                    : 'The box has no record of this.'}
              </p>
            )}
          </div>
        </div>
      )}
      <div className="p-6">
        {f.status !== 'open' ? (
          <p className="text-[15px]">
            <b className="font-medium">{f.decidedBy}</b> {f.status} this {onDay(f.decidedAt!)}.{' '}
            <span className="text-soft">{f.reason}</span>
          </p>
        ) : (
          <>
            {draft ? (
              <div className="mb-5">
                <label htmlFor="draft" className="text-sm font-medium">
                  Draft note{' '}
                  <span className="font-normal text-faint">
                    written by {draft.writer === 'Claude' ? 'Claude' : 'a template'}. Change anything before you sign.
                  </span>
                </label>
                <textarea
                  id="draft"
                  value={draft.text}
                  onChange={(e) => setDraft({ ...draft, text: e.target.value })}
                  rows={5}
                  className="field mt-1"
                />
              </div>
            ) : (
              <Button look="plain" busy={drafting} onClick={write} className="mb-5">
                <Sparkles size={15} />
                Draft the note for me
              </Button>
            )}
            <div data-guide="decide">
              {canDecide ? (
                <div className="flex flex-wrap items-center gap-2">
                  <Button look="bad" onClick={() => setAsk('yes')}>
                    <Check size={16} />
                    It's a real problem
                  </Button>
                  <Button look="plain" onClick={() => setAsk('no')}>
                    <X size={16} />
                    Clear it, with a reason
                  </Button>
                  <Link
                    to={`/samples/${f.sampleId}`}
                    className="ml-auto flex min-h-10 items-center gap-1.5 text-sm font-medium text-pen hover:underline"
                  >
                    Whole record <ArrowRight size={15} />
                  </Link>
                </div>
              ) : (
                <HandOver>a quality officer decides whether this problem is real.</HandOver>
              )}
            </div>
          </>
        )}
      </div>
      <SignDialog
        open={ask !== null}
        title={ask === 'yes' ? 'Confirm this problem' : 'Clear this problem'}
        yes={ask === 'yes' ? 'Sign: real problem' : 'Sign: cleared'}
        look={ask === 'yes' ? 'bad' : 'main'}
        needNote={ask === 'no'}
        noteLabel={ask === 'yes' ? 'Note' : 'Why it is not a problem'}
        start={ask === 'yes' ? draft?.text : ''}
        onSign={decide}
        onClose={() => setAsk(null)}
      />
    </motion.article>
  )
}
