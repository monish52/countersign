import { motion } from 'motion/react'
import { useState } from 'react'
import type { Method, Step } from '../../api'
import { Button } from '../../ui'
import { type Act, Slider, Station } from './parts'

export function Machine({ id, step, method, act, runs }: { id: string; step: Step; method: Method; act: Act; runs: number }) {
  const [real, setReal] = useState(99.6),
    [run, setRun] = useState<'idle' | 'running' | number>('idle'),
    [ran, setRan] = useState({ count: 0, value: real })
  const pass = (v: number) => v >= (method.low ?? -Infinity) && v <= (method.high ?? Infinity)
  const go = async () => {
    setRun('running')
    setRan((r) => ({ count: r.count + 1, value: real }))
    await new Promise((r) => setTimeout(r, 2300))
    const value = Number((real + (Math.random() - 0.5) * 0.3).toFixed(1))
    const e = await act('run', { sampleId: id, step: step.key, value })
    setRun(e?.value ?? 'idle')
  }
  const peak = 14 + (ran.value - 90) * 5.6
  return (
    <Station
      title={step.label}
      help={`Set how much medicine is really in the tablet. The limit is ${method.limit}. Try a failing run, then a passing one, and "forget" the first on the sheet.`}
      controls={
        <>
          <Slider
            label="Really in the tablet"
            min={94}
            max={104}
            step={0.1}
            value={real}
            onChange={(v) => {
              setReal(v)
              setRun('idle')
            }}
            show={`${real.toFixed(1)} %`}
          />
          <Button onClick={go} busy={run === 'running'}>
            {runs ? 'Run it again' : 'Start the run'}
          </Button>
        </>
      }
    >
      <div className="glass w-full max-w-[560px] p-5">
        <svg viewBox="0 0 400 130" className="w-full" aria-hidden>
          <path d="M0 120H400" stroke="#34473f" />
          {[30, 60, 90].map((y) => (
            <path key={y} d={`M0 ${y}H400`} stroke="#2a3c35" strokeDasharray="2 5" />
          ))}
          {ran.count > 0 && (
            <motion.path
              key={ran.count}
              d={`M0 118 C60 118 70 ${108} 84 ${108} S100 118 130 118 C190 118 200 ${118 - peak} 216 ${118 - peak} S240 118 280 118 C300 118 306 110 314 110 S326 118 400 118`}
              fill="none"
              stroke="#b6ee7a"
              strokeWidth="2.2"
              initial={{ pathLength: 0 }}
              animate={{ pathLength: 1 }}
              transition={{ duration: 2.2, ease: 'linear' }}
            />
          )}
        </svg>
        <div className="mt-2 flex items-baseline justify-between">
          <span className="digits text-[30px]">
            {typeof run === 'number' ? `${run.toFixed(1)} %` : run === 'running' ? 'RUNNING' : 'READY'}
          </span>
          {typeof run === 'number' && (
            <span className={`rounded-full px-3 py-0.5 text-sm font-medium ${pass(run) ? 'bg-ok text-white' : 'bg-bad text-white'}`}>
              {pass(run) ? 'Within the limit' : 'Fails the limit'}
            </span>
          )}
        </div>
      </div>
    </Station>
  )
}
