import { motion } from 'motion/react'
import { useState } from 'react'
import type { Method } from '../../../api'
import { Button } from '../../../ui'
import { Slider, Station, type StationProps } from '../parts'

/** The machine that measures how much medicine is in a tablet. A computer runs it and saves each result as a file. */
export function Hplc({ id, step, method, act }: StationProps & { method: Method }) {
  const [real, setReal] = useState(step.typical),
    [busy, setBusy] = useState(false),
    [ran, setRan] = useState({ count: 0, value: step.typical })
  const run = async () => {
    setBusy(true)
    setRan((r) => ({ count: r.count + 1, value: real }))
    await new Promise((r) => setTimeout(r, 2200))
    await act('practice/hplc', { sampleId: id, value: real })
    await new Promise((r) => setTimeout(r, 900))
    setBusy(false)
  }
  const peak = 14 + (ran.value - 90) * 5.6
  return (
    <Station
      title={step.label}
      help={`${step.help} The limit is ${method.limit}. Try a run that fails, then one that passes, and see what the officer gets.`}
      controls={
        <>
          <Slider
            label="Medicine in the tablet"
            min={94}
            max={104}
            step={0.1}
            value={real}
            onChange={setReal}
            show={`${real.toFixed(1)} %`}
          />
          <Button onClick={run} busy={busy}>
            {busy ? 'Running' : 'Start the run'}
          </Button>
        </>
      }
    >
      <div className="glass w-full max-w-[560px] p-5">
        <svg viewBox="0 0 400 130" className="w-full" aria-hidden>
          <path d="M0 120H400" stroke="#34473f" />
          {ran.count > 0 && (
            <motion.path
              key={ran.count}
              d={`M0 118 C60 118 70 108 84 108 S100 118 130 118 C190 118 200 ${118 - peak} 216 ${118 - peak} S240 118 280 118 C300 118 306 110 314 110 S326 118 400 118`}
              fill="none"
              stroke="#b6ee7a"
              strokeWidth="2.2"
              initial={{ pathLength: 0 }}
              animate={{ pathLength: 1 }}
              transition={{ duration: 2.2, ease: 'linear' }}
            />
          )}
        </svg>
        <span className="mt-2 block font-mono text-[13px] text-digit-dim">
          {busy ? 'RUNNING' : 'READY. Each result is saved as result.csv'}
        </span>
      </div>
    </Station>
  )
}
