import { motion } from 'motion/react'
import { useEffect, useRef, useState } from 'react'
import type { BoxLive, Step } from '../../api'
import { Button } from '../../ui'
import { type Act, Slider, Station } from './parts'

export function Scale({
  id,
  step,
  live,
  act,
  next,
  byItself,
}: {
  id: string
  step: Step
  live: BoxLive | null
  act: Act
  next: () => void
  /** For a test without paper: the box records the weight as soon as it is steady. */
  byItself?: boolean
}) {
  const decimals = step.unit === 'g' ? 4 : 2
  const [typical] = useState(() => step.typical * (1 + (Math.random() - 0.5) * 0.004))
  const [amount, setAmount] = useState(100)
  const [on, setOn] = useState(false),
    [busy, setBusy] = useState(false)
  const pan = useRef<HTMLDivElement>(null)
  const weight = Number(((typical * amount) / 100).toFixed(decimals))
  const s = live?.scale
  const real = s?.real ?? false
  // The practice scale is settled when it shows the weight we put on it. A real one just has to be steady, with something on it.
  const settled = s?.stable && (real ? Math.abs(s.value) >= 0.001 : on && Math.abs(s.value - weight) < 10 ** -decimals)

  const place = async (v = weight) => {
    setOn(true)
    await act('scale/place', { sampleId: id, step: step.key, value: v, unit: step.unit, decimals, byItself })
  }
  const off = async () => {
    setOn(false)
    await act('scale/clear')
  }
  const save = async () => {
    setBusy(true)
    const done = await act('scale/save', { sampleId: id, step: step.key })
    if (done && !real) await off()
    setBusy(false)
    if (done) next()
  }
  // Changing the amount while it is on the pan moves the reading, like adding powder.
  useEffect(() => {
    if (!on) return
    const t = setTimeout(() => place(), 180)
    return () => clearTimeout(t)
  }, [amount]) // eslint-disable-line react-hooks/exhaustive-deps
  // Tells the box which sample and step the next weight belongs to, so it can also name a weight nobody saved.
  useEffect(() => {
    act('scale/work', { sampleId: id, step: step.key, byItself })
    return () => {
      act('scale/clear')
    }
  }, []) // eslint-disable-line react-hooks/exhaustive-deps

  return (
    <Station
      title={step.label}
      help={
        byItself ? (
          `${step.help} Put the dish on the scale. Once the weight is steady, the box records it.`
        ) : (
          <>
            {step.help} Drag the dish onto the scale, wait for it to settle, then save. The box prints a sticker with the weight on it. Take
            it off without saving and the box notices that too.
          </>
        )
      }
      controls={
        real && byItself ? (
          <p className="text-soft">
            {s?.clearFirst ? 'Empty the scale first. It still holds the last weighing.' : 'Nothing to press. The box is listening.'}
          </p>
        ) : real ? (
          <Button onClick={save} busy={busy} disabled={!settled}>
            Save the weight
          </Button>
        ) : (
          <>
            <Slider
              label="Powder"
              min={90}
              max={110}
              step={0.5}
              value={amount}
              onChange={setAmount}
              show={`${weight.toFixed(decimals)} ${step.unit}`}
            />
            {on ? (
              <>
                <Button look="plain" onClick={off}>
                  Take it off
                </Button>
                {!byItself && (
                  <Button onClick={save} busy={busy} disabled={!settled}>
                    Save the weight
                  </Button>
                )}
              </>
            ) : (
              <Button onClick={() => place()}>Put it on the scale</Button>
            )}
          </>
        )
      }
    >
      <div className="relative h-[270px] w-full max-w-[560px] max-sm:[zoom:.65]">
        <div className="absolute right-4 bottom-0 w-[300px]">
          <div
            ref={pan}
            className="mx-auto h-3.5 w-[190px] rounded-[50%/100%] bg-[linear-gradient(#f4f7f5,#a9b6af)] shadow-[0_3px_0_#8b9a92]"
          />
          <div className="mx-auto h-3 w-12 bg-[#8b9a92]" />
          <div className="rounded-2xl border border-[#b6c1bb] bg-[linear-gradient(#f8faf9,#dde4e0)] p-4 shadow-[0_26px_40px_-20px_rgb(22_35_31/.55)]">
            <div className="rounded-lg bg-glass px-4 py-3 text-right shadow-[inset_0_2px_8px_rgb(0_0_0/.5)]">
              <span className="digits text-[34px] leading-none">{s ? s.value.toFixed(s.unit === 'g' ? 4 : 2) : '-.--'}</span>
              <span className="ml-2 font-mono text-digit-dim">{s?.unit}</span>
              <span className={`mt-1.5 block text-left font-mono text-[12px] ${on && settled ? 'text-digit' : 'text-digit-dim'}`}>
                {on ? (settled ? (byItself ? 'STEADY, RECORDED' : 'STEADY') : 'SETTLING') : 'READY'}
              </span>
            </div>
          </div>
        </div>
        <motion.div
          drag={!on}
          dragSnapToOrigin={!on}
          dragMomentum={false}
          whileDrag={{ scale: 1.06 }}
          onDragEnd={(_, i) => {
            const r = pan.current?.getBoundingClientRect()
            if (r && i.point.x - scrollX > r.left - 30 && i.point.x - scrollX < r.right + 30 && i.point.y - scrollY < r.bottom + 40) place()
          }}
          animate={on ? { x: 0, y: 0 } : {}}
          className={`absolute z-10 ${on ? 'right-[116px] bottom-[146px]' : 'bottom-2 left-6 cursor-grab active:cursor-grabbing'}`}
        >
          <div className="relative h-[54px] w-[104px]">
            <div
              className="absolute bottom-[14px] left-1/2 -translate-x-1/2 rounded-[50%_50%_8px_8px] bg-[linear-gradient(#fff,#e7e2d3)]"
              style={{ width: 44 + amount * 0.3, height: 12 + (amount - 88) * 1.1 }}
            />
            <div className="absolute inset-x-0 bottom-0 h-5 rounded-[6px_6px_40px_40px] border border-[#9fb0a8] bg-white/75" />
          </div>
        </motion.div>
      </div>
    </Station>
  )
}
