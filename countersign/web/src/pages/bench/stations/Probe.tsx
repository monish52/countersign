import { motion } from 'motion/react'
import { useState } from 'react'
import { Button } from '../../../ui'
import { Slider, Station, type StationProps } from '../parts'

/** The pH meter. It sends its own reading once the number stops moving, so there is nothing to save. */
export function Probe({ id, step, live, act, by }: StationProps) {
  const [real, setReal] = useState(step.typical),
    [busy, setBusy] = useState(false)
  const said = live?.machines.find((m) => m.id === 'PH-01')?.lastText?.split(',')
  const dip = async () => {
    setBusy(true)
    await act('practice/dip', { sampleId: id, value: real, by })
    await new Promise((r) => setTimeout(r, 2200))
    setBusy(false)
  }
  return (
    <Station
      title={step.label}
      help={step.help}
      controls={
        <>
          <Slider
            label="How acidic the syrup is"
            min={3.5}
            max={6.5}
            step={0.01}
            value={real}
            onChange={setReal}
            show={`${real.toFixed(2)} pH`}
          />
          <Button onClick={dip} busy={busy}>
            {busy ? 'Waiting for it to settle' : 'Dip the probe'}
          </Button>
        </>
      }
    >
      <div className="flex flex-wrap items-end justify-center gap-x-10 gap-y-6">
        <div className="relative h-[190px] w-[110px]">
          <div className="absolute inset-x-0 bottom-0 h-[130px] rounded-b-2xl border-2 border-t-0 border-[#9fb0a8] bg-[linear-gradient(transparent_34%,#e7b7a4_34%)]" />
          <motion.div
            animate={{ y: busy ? 62 : 0 }}
            transition={{ type: 'spring', stiffness: 120, damping: 16 }}
            className="absolute top-0 left-1/2 h-[110px] w-3 -translate-x-1/2 rounded-full bg-[linear-gradient(#22332d_70%,#b6ee7a_70%)]"
          />
        </div>
        <div className="glass w-[250px] max-w-full p-5">
          <span className="digits block text-[42px] leading-none">{said?.[1] ?? '-.--'}</span>
          <span className="mt-2 block font-mono text-[13px] text-digit-dim">
            {busy ? (said?.[4] === 'STEADY' ? 'STEADY, SENT' : 'SETTLING') : said?.[1] ? 'LAST READING' : 'READY'}
          </span>
        </div>
      </div>
    </Station>
  )
}
