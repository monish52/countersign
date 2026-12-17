import { Undo2 } from 'lucide-react'
import { useState } from 'react'
import { type BoxEvent, clock, num, refOf, type SampleFull, type Step } from '../../api'
import { decimalsFor, show } from '../../readings'
import { Button, Dialog } from '../../ui'

/** The readings of one step. A reading can be left out, and it never disappears. */
export function ReadingList({
  step,
  d,
  readings,
  locked,
  onDoNotUse,
  onUseAgain,
}: {
  step: Step
  d: SampleFull
  readings: BoxEvent[]
  locked: boolean
  onDoNotUse: (e: BoxEvent, reason: string) => Promise<boolean>
  onUseAgain: (e: BoxEvent) => void
}) {
  const [asking, setAsking] = useState<BoxEvent | null>(null)
  const typed = d.direct!.typed.findLast((t) => t.step === step.key)
  const used = new Set(d.direct!.used)
  const unsaved = d.events.filter((e) => e.step === step.key && e.type === 'weight_unsaved')
  const all = [...readings, ...unsaved].sort((a, b) => a.seq - b.seq)
  if (!all.length && !typed) return null
  return (
    <ul className="space-y-1.5 px-3.5 pb-3">
      {all.map((e) => {
        const why = d.direct!.notUsed.find((n) => n.boxId === e.boxId && n.seq === e.seq)
        const counts = used.has(refOf(e))
        const isScan = e.type === 'scan' || e.type === 'plate_label'
        return (
          <li key={refOf(e)} className="rounded-lg bg-bench px-3 py-2 text-sm">
            <div className="flex items-baseline justify-between gap-3">
              <span className={`font-mono text-[15px] ${why ? 'text-soft line-through' : ''}`}>
                {isScan ? (e.unit ? `Scanned at ${e.unit}` : e.type === 'scan' ? 'Scanned' : 'Label printed') : show(d, e)}
              </span>
              <span className="text-soft">{clock(e.at)}</span>
            </div>
            {why && <p className="mt-0.5 text-soft">Not used: {why.reason}</p>}
            {!isScan && !why && !counts && <p className="mt-0.5 text-bad">Not used, and no reason given</p>}
            {!isScan && !locked && (
              <div className="mt-1">
                {why ? (
                  <button onClick={() => onUseAgain(e)} className="flex items-center gap-1 text-pen hover:underline max-sm:min-h-10">
                    <Undo2 size={13} />
                    Use it again
                  </button>
                ) : (
                  <button onClick={() => setAsking(e)} className="text-pen hover:underline max-sm:min-h-10">
                    {counts ? "Don't use this reading" : 'Give a reason'}
                  </button>
                )}
              </div>
            )}
          </li>
        )
      })}
      {typed && !readings.some((e) => used.has(refOf(e))) && (
        <li className="rounded-lg bg-warn-bg px-3 py-2 text-sm">
          <div className="flex items-baseline justify-between gap-3">
            <span className="font-mono text-[15px]">
              {num(typed.value, decimalsFor(d, step.key))} {step.unit}
            </span>
            <span className="text-soft">{clock(typed.typedAt)}</span>
          </div>
          <p className="mt-0.5 text-warn">Typed by hand. The officer will see that.</p>
        </li>
      )}
      <WhyNot reading={asking} text={asking ? show(d, asking) : ''} onClose={() => setAsking(null)} onSay={onDoNotUse} />
    </ul>
  )
}

const reasons = ['Spilled', 'Wrong sample', 'The machine was not ready', 'Something shook the machine']

export function WhyNot({
  reading,
  text,
  onClose,
  onSay,
}: {
  reading: BoxEvent | null
  text: string
  onClose: () => void
  onSay: (e: BoxEvent, reason: string) => Promise<boolean>
}) {
  const [why, setWhy] = useState(''),
    [busy, setBusy] = useState(false)
  const close = () => {
    setWhy('')
    onClose()
  }
  const save = async (e: { preventDefault: () => void }) => {
    e.preventDefault()
    setBusy(true)
    if (await onSay(reading!, why)) close()
    setBusy(false)
  }
  return (
    <Dialog open={reading !== null} title="Why doesn't this reading count?" onClose={close}>
      <form onSubmit={save}>
        <p className="text-soft">
          <span className="font-mono text-ink">{text}</span> stays in the record. The quality officer will see it with your reason.
        </p>
        <div className="mt-4 flex flex-wrap gap-2">
          {reasons.map((r) => (
            <button
              key={r}
              type="button"
              onClick={() => setWhy(r)}
              aria-pressed={why === r}
              className={`rounded-full border px-3.5 py-1.5 text-sm max-sm:min-h-10 ${why === r ? 'border-ink bg-ink text-white' : 'border-line bg-white hover:border-ink'}`}
            >
              {r}
            </button>
          ))}
        </div>
        <label className="mt-4 block text-sm font-medium">
          Or say it in your own words
          <input
            data-first
            value={why}
            maxLength={120}
            onChange={(e) => setWhy(e.target.value)}
            className="field mt-1 font-normal"
            autoFocus
          />
        </label>
        <div className="mt-5 flex justify-end gap-2">
          <Button type="button" look="ghost" onClick={close}>
            Cancel
          </Button>
          <Button busy={busy} disabled={!why.trim()}>
            Don't use this reading
          </Button>
        </div>
      </form>
    </Dialog>
  )
}
