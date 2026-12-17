import { useState } from 'react'
import type { Step } from '../../api'
import { Button } from '../../ui'
import { type Act, Station } from './parts'

/** Bars drawn from the code itself, so every label looks different. */
const Bars = ({ code }: { code: string }) => (
  <div className="flex h-14 items-stretch gap-[2px]" aria-hidden>
    {[...code, ...code].flatMap((c, i) =>
      [1 + (c.charCodeAt(0) % 3), 1 + ((c.charCodeAt(0) >> 2) % 3)].map((w, j) => (
        <span key={`${i}-${j}`} className={j ? 'bg-transparent' : 'bg-ink'} style={{ width: w * 1.6 }} />
      )),
    )}
  </div>
)

export function Scanner({ id, step, act, next }: { id: string; step: Step; act: Act; next: () => void }) {
  const [busy, setBusy] = useState(false)
  const scan = async () => {
    setBusy(true)
    await new Promise((r) => setTimeout(r, 750))
    const ok = await act('scan', { sampleId: id, step: step.key })
    setBusy(false)
    if (ok) next()
  }
  return (
    <Station
      title={step.label}
      help="Point the scanner at the label. If nobody scans it, the sheet will claim a test that has no sample."
      controls={
        <Button onClick={scan} busy={busy}>
          Scan the label
        </Button>
      }
    >
      <button
        onClick={scan}
        disabled={busy}
        className="relative rounded-lg border border-line bg-white px-7 pt-5 pb-3.5 text-left shadow-[0_22px_40px_-18px_rgb(22_35_31/.4)]"
      >
        <span className="text-[13px] text-soft">Sample</span>
        <span className="block font-mono text-2xl font-medium">{id}</span>
        <div className="relative mt-3">
          <Bars code={id} />
          {busy && (
            <span className="absolute inset-x-[-14px] top-0 h-1 rounded-full bg-[#ff3b30] shadow-[0_0_14px_3px_rgb(255_59_48/.7)] [animation:beam_.75s_ease-in-out]" />
          )}
        </div>
      </button>
    </Station>
  )
}
