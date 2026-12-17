import { useState } from 'react'
import { Button } from '../../../ui'
import { Slider, Station, type StationProps } from '../parts'

/** The glove tester saves a file, always under the same name. The box takes a copy before the next one replaces it. */
export function LeakTester({ id, step, live, act, limit, again }: StationProps & { limit: string; again: boolean }) {
  const [loss, setLoss] = useState(step.typical),
    [busy, setBusy] = useState(false)
  const [ran, setRan] = useState(again)
  const file = ran && !busy ? live?.machines.find((m) => m.id === 'LT-01')?.lastText : undefined
  const test = async () => {
    setBusy(true)
    await new Promise((r) => setTimeout(r, 1500))
    await act('practice/leak-test', { sampleId: id, value: loss })
    await new Promise((r) => setTimeout(r, 900))
    setRan(true)
    setBusy(false)
  }
  return (
    <Station
      title={step.label}
      help={
        <>
          {step.help} The limit is {limit}. This machine saves every result as <span className="font-mono text-[14px]">report.csv</span>, so
          each one wipes out the last. Try a glove with a hole, then a good one.
        </>
      }
      controls={
        <>
          <Slider
            label="Size of the hole"
            min={2}
            max={120}
            step={1}
            value={loss}
            onChange={setLoss}
            show={loss > 20 ? 'Big enough to fail' : 'Small or none'}
          />
          <Button onClick={test} busy={busy}>
            {busy ? 'Testing' : 'Run the test'}
          </Button>
        </>
      }
    >
      <div className="flex flex-wrap items-center justify-center gap-x-10 gap-y-6">
        <svg viewBox="0 0 120 150" className="h-[190px]" aria-hidden>
          <path
            d="M34 146V84L14 58q-5-8 3-11t13 5l8 12V20q0-8 7-8t7 8v34-42q0-8 7.500-8t7.500 8v42-36q0-8 7-8t7 8v40-24q0-7 6.500-7t6.500 7v62q0 18-12 30v22z"
            fill="#f3ede0"
            stroke="#8b9a92"
            strokeWidth="3"
            className={busy ? '[animation:pulse-dot_1.2s_infinite]' : ''}
          />
          {loss > 20 && <circle cx="60" cy="96" r={2 + loss / 22} fill="#b3261e" />}
        </svg>
        <div className="glass w-[260px] max-w-full p-5">
          <span className="block font-mono text-[13px] text-digit-dim">LAST FILE</span>
          <span className="digits mt-1 block text-[19px]">{file ?? 'None yet'}</span>
          <span className="mt-2 block text-sm text-digit-dim">The box keeps every version it sees.</span>
        </div>
      </div>
    </Station>
  )
}
