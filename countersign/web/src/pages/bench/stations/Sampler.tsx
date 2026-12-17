import { motion } from 'motion/react'
import { useState } from 'react'
import { Button } from '../../../ui'
import { Station, type StationProps } from '../parts'

/** The air sampler. It pulls air over the plate and reports how much, on its own. */
export function Sampler({ id, step, live, act, by }: StationProps) {
  const [busy, setBusy] = useState(false)
  const said = live?.machines.find((m) => m.id === 'AS-01')?.lastText?.split(',')
  const litres = busy ? Number(said?.[2] ?? 0) : 0
  const start = async () => {
    setBusy(true)
    await act('practice/sample-air', { sampleId: id, value: step.typical, by })
    await new Promise((r) => setTimeout(r, 2200))
    setBusy(false)
  }
  return (
    <Station
      title={step.label}
      help={step.help}
      controls={
        <Button onClick={start} busy={busy}>
          {busy ? 'Drawing air' : 'Start the sampler'}
        </Button>
      }
    >
      <div className="flex flex-wrap items-center justify-center gap-x-10 gap-y-6">
        <div className="relative grid size-[150px] place-items-center rounded-full bg-[radial-gradient(#f8faf9,#c3cdc7)] shadow-[0_20px_36px_-18px_rgb(22_35_31/.5)]">
          {Array.from({ length: 12 }, (_, i) => (
            <motion.span
              key={i}
              className="absolute size-2 rounded-full bg-glass/60"
              style={{ transform: `rotate(${i * 30}deg) translateY(-52px)` }}
              animate={busy ? { opacity: [0.2, 1, 0.2] } : { opacity: 0.6 }}
              transition={busy ? { repeat: Infinity, duration: 0.9, delay: i * 0.07 } : undefined}
            />
          ))}
          <span className="size-14 rounded-full border border-[#9fb0a8] bg-[#ddc181]" />
        </div>
        <div className="glass w-[220px] max-w-full p-5">
          <span className="digits block text-[38px] leading-none">{litres.toLocaleString('en-GB')}</span>
          <span className="mt-2 block font-mono text-[13px] text-digit-dim">LITRES OF AIR</span>
          <span className="mt-3 block h-1.5 overflow-hidden rounded-full bg-glass-line">
            <motion.span className="block h-full bg-digit" animate={{ width: `${(litres / step.typical) * 100}%` }} />
          </span>
        </div>
      </div>
    </Station>
  )
}
