import { Check, Minus, Pencil, Tag, X } from 'lucide-react'
import { motion } from 'motion/react'
import type { BoxEvent, Entry, Field, Finding, Method, SampleFull } from '../../api'
import { refOf, refsIn } from '../../api'
import { Readout, SheetCrop } from '../../ui'

type Side = { method: Method; entries: Entry[]; findings: Finding[]; url?: string; setHover: (k: string | null) => void; hasSheet: boolean }

/** One bench step: the handwriting on the left, the signed record on the right, and whether they agree in between. */
export function Row({
  stepKey,
  label,
  method,
  entries,
  events,
  prints,
  stickers,
  findings,
  url,
  setHover,
  hasSheet,
  waiting,
  at,
}: Side & {
  stepKey: string
  label: string
  events: BoxEvent[]
  prints: BoxEvent[]
  stickers: SampleFull['stickers']
  waiting: boolean
  at: number
}) {
  const fields = method.fields.filter((f) => f.step === stepKey)
  const mine = events.filter((e) => e.step === stepKey)
  const bad = findings.filter((f) => f.status !== 'cleared' && (f.step === stepKey || fields.some((x) => x.key === f.field)))
  const left = new Set(bad.filter((f) => ['UNREPORTED_REPEAT', 'UNSAVED_WEIGHING'].includes(f.rule)).flatMap((f) => [...refsIn(f)]))
  const main = mine.filter((e) => !left.has(refOf(e))),
    extra = mine.filter((e) => left.has(refOf(e)))
  const decimals = fields.find((f) => f.kind === 'number' || f.kind === 'count')?.decimals ?? 2
  const broken = bad.some((f) => !['UNREPORTED_REPEAT', 'UNSAVED_WEIGHING'].includes(f.rule))
  const printed = (e: BoxEvent) => {
    const n = prints.filter((p) => p.boxId === e.boxId && p.value === e.seq).length
    return n ? (
      <p className="mt-1.5 flex items-center gap-1.5 text-sm text-[#cfdad5]">
        <Tag size={13} />
        Sticker {e.seq} printed{n > 1 ? ` ${n} times` : ''}
      </p>
    ) : null
  }
  const sticker = stickers.find((s) => fields.some((f) => f.key === s.field))
  const state = !hasSheet || waiting ? 'wait' : broken ? 'bad' : main.length ? 'ok' : 'wait'
  return (
    <motion.div
      data-guide={broken ? 'mismatch' : undefined}
      initial={{ opacity: 0, y: 10 }}
      animate={{ opacity: 1, y: 0 }}
      transition={{ delay: at * 0.09 }}
    >
      <h3 className="mb-1.5 font-sans text-[13px] tracking-normal text-soft">{label}</h3>
      <div className="grid grid-cols-[1fr_64px_1fr] items-center">
        {hasSheet && sticker ? (
          <StuckCard {...{ sticker, entries, findings, url, setHover }} />
        ) : hasSheet ? (
          <PaperCard fields={fields} {...{ entries, findings, url, setHover }} />
        ) : (
          <Missing>Not written yet</Missing>
        )}
        <Verdict state={state} delay={0.2 + at * 0.12} />
        <div className="space-y-2">
          {main.map((e) => (
            <Readout key={refOf(e)} event={e} decimals={decimals}>
              {printed(e)}
            </Readout>
          ))}
          {main.length === 0 && (
            <Missing dark bad={hasSheet && !waiting}>
              {hasSheet ? 'The box saw nothing' : 'Nothing yet'}
            </Missing>
          )}
        </div>
      </div>
      {extra.map((e) => (
        <div key={refOf(e)} data-guide="hidden" className="mt-2 grid grid-cols-[1fr_64px_1fr] items-center">
          <div className="rounded-md border-2 border-dashed border-bad/60 px-4 py-3 text-[15px] text-bad">
            {prints.some((p) => p.boxId === e.boxId && p.value === e.seq)
              ? `Sticker ${e.seq} was printed, but isn't here`
              : 'Not written on the sheet'}
          </div>
          <Verdict state="bad" delay={0.4 + at * 0.12} />
          <Readout event={e} decimals={decimals}>
            {printed(e)}
            <p className="mt-1.5 text-sm text-[#ffb4a8]">
              {e.type === 'weight_unsaved'
                ? 'Settled, then taken off without saving'
                : method.resultField === fields.find((f) => f.kind === 'number')?.key &&
                    e.value !== undefined &&
                    ((method.low !== undefined && method.low !== null && e.value < method.low) ||
                      (method.high !== undefined && method.high !== null && e.value > method.high))
                  ? 'This run failed the limit'
                  : bad.some((f) => f.rule === 'UNREPORTED_REPEAT' && f.severity === 'minor')
                    ? 'Done again. The sheet has a remark'
                    : 'A repeat nobody mentioned'}
            </p>
          </Readout>
        </div>
      ))}
    </motion.div>
  )
}

/** A row with a sticker on it: the picture of the sticker, and what the signed record behind it says. */
function StuckCard({
  sticker,
  entries,
  findings,
  url,
  setHover,
}: {
  sticker: SampleFull['stickers'][number]
  entries: Entry[]
  findings: Finding[]
  url?: string
  setHover: (k: string | null) => void
}) {
  const e = entries.find((x) => x.key === sticker.field)
  const bad = findings.some((f) => f.field === sticker.field && f.status !== 'cleared' && f.rule.startsWith('STICKER'))
  return (
    <div onMouseEnter={() => setHover(sticker.field)} onMouseLeave={() => setHover(null)} className="paper min-w-0 px-3 py-2.5">
      <SheetCrop url={url} box={e?.box} height={50} className="rounded-sm" />
      <p className={`mt-1.5 flex items-center gap-1.5 text-[13px] ${bad ? 'text-bad' : 'text-[#6a6347]'}`}>
        <Tag size={13} />
        {!e?.value
          ? 'Code read, but no signed record fits it.'
          : bad
            ? 'Code read. Look at the problem beside it.'
            : 'Code read. The number comes from the signed record.'}
      </p>
    </div>
  )
}

const Missing = ({ children, dark, bad }: { children: string; dark?: boolean; bad?: boolean }) => (
  <div
    className={`rounded-xl border-2 border-dashed px-4 py-5 text-[15px] ${bad ? 'border-bad/60 text-bad' : dark ? 'border-[#aab6b0] text-faint' : 'border-paper-line bg-paper/50 text-faint'}`}
  >
    {children}
  </div>
)

/** The mark between the two sides. */
function Verdict({ state, delay }: { state: 'ok' | 'bad' | 'wait'; delay: number }) {
  const color = state === 'ok' ? 'bg-ok' : state === 'bad' ? 'bg-bad' : 'bg-[#aab6b0]'
  return (
    <div
      className="relative grid h-full min-h-12 place-items-center"
      aria-label={state === 'ok' ? 'They agree' : state === 'bad' ? 'They disagree' : 'Not compared yet'}
    >
      <motion.span
        initial={{ scaleX: 0 }}
        animate={{ scaleX: 1 }}
        transition={{ delay, duration: 0.35 }}
        className={`absolute inset-x-0 top-1/2 h-0.5 origin-left ${state === 'bad' ? 'bg-[repeating-linear-gradient(90deg,var(--color-bad)_0_5px,transparent_5px_10px)]' : color}`}
      />
      <motion.span
        initial={{ scale: 0 }}
        animate={{ scale: 1 }}
        transition={{ delay: delay + 0.25, type: 'spring', stiffness: 480, damping: 20 }}
        className={`relative grid size-7 place-items-center rounded-full text-white ${color}`}
      >
        {state === 'ok' ? <Check size={16} /> : state === 'bad' ? <X size={16} /> : <Minus size={16} />}
      </motion.span>
    </div>
  )
}

function PaperCard({
  fields,
  entries,
  findings,
  url,
  setHover,
}: {
  fields: Field[]
  entries: Entry[]
  findings: Finding[]
  url?: string
  setHover: (k: string | null) => void
}) {
  return (
    <div className="paper divide-y divide-paper-line">
      {fields.map((f) => {
        const e = entries.find((x) => x.key === f.key)
        const bad = findings.some((x) => x.field === f.key && x.status !== 'cleared' && x.rule !== 'UNREPORTED_REPEAT')
        return (
          <div
            key={f.key}
            onMouseEnter={() => setHover(f.key)}
            onMouseLeave={() => setHover(null)}
            className="grid grid-cols-[minmax(0,1fr)_auto] items-center gap-3 px-3 py-1.5"
          >
            <SheetCrop url={url} box={e?.box} className="rounded-sm" />
            <span className="text-right leading-tight">
              <span className="block text-[13px] text-[#6a6347]">{f.label}</span>
              <span className={`font-mono text-[15px] font-medium ${bad ? 'text-bad' : 'text-ink'}`}>
                {e?.value ?? 'Blank'}
                {e?.value && f.unit && f.kind !== 'count' ? ` ${f.unit}` : ''}
              </span>
              {e?.confirmedBy && (
                <span className="flex items-center justify-end gap-1 text-[12px] text-[#6a6347]">
                  <Pencil size={11} />
                  {e.confirmedBy}
                </span>
              )}
            </span>
          </div>
        )
      })}
    </div>
  )
}

/** Entries no device can prove: signatures, remarks and worked-out results. */
export function People({ method, entries, findings, url, setHover, hasSheet }: Side) {
  if (!hasSheet) return null
  const fields = method.fields.filter((f) => !f.step && (f.kind !== 'text' || entries.find((e) => e.key === f.key)?.value))
  return (
    <div>
      <h3 className="mb-1.5 font-sans text-[13px] tracking-normal text-soft">Checked from the paper itself</h3>
      <div className="grid grid-cols-[1fr_64px_1fr] items-center">
        <PaperCard {...{ fields, entries, findings, url, setHover }} />
        <Verdict state={findings.some((f) => f.status !== 'cleared' && fields.some((x) => x.key === f.field)) ? 'bad' : 'ok'} delay={0.6} />
        <div className="rounded-xl border border-line bg-card px-4 py-3 text-sm text-soft">
          {method.formula ? `Worked out again: ${method.formula.replace(' x ', ' × ')}. ` : ''}Two different people must sign.
        </div>
      </div>
    </div>
  )
}
