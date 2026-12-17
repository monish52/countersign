import { ArrowLeft, ArrowRight, X } from 'lucide-react'
import { motion } from 'motion/react'
import { useEffect, useState } from 'react'
import { useNavigate } from 'react-router-dom'
import { type SampleLine, useGet } from './api'
import { Button, useToast } from './ui'

/** Scrolls to the thing a step talks about and draws a ring round it. The page may still be loading, so it waits a little. */
async function point(spot: string) {
  for (let i = 0; i < 40; i++) {
    const it = document.querySelector(`[data-guide="${spot}"]`)
    if (it) {
      await new Promise((r) => setTimeout(r, 500)) // the rows slide in first
      it.scrollIntoView({ block: 'center', behavior: 'smooth' })
      const ring = (opacity: number, gap: number) => ({
        outline: `4px solid rgb(31 58 158 / ${opacity})`,
        outlineOffset: `${gap}px`,
        borderRadius: '12px',
      })
      it.animate([ring(0, 18), ring(1, 6), ring(1, 6), ring(1, 6), ring(0, 6)], { duration: 3500, easing: 'ease-out' })
      return true
    }
    await new Promise((r) => setTimeout(r, 100))
  }
  return false
}

/** Walks a visitor through the product in about four minutes. Each step opens the right page. */
export default function Guide({ onClose }: { onClose: () => void }) {
  const [at, setAt] = useState(() => Number(sessionStorage.getItem('guide-step') ?? 0))
  const go = useNavigate()
  const samples = useGet<SampleLine[]>('/samples').data ?? []
  const hidden = samples.find((s) => s.methodId === 'strength' && s.status === 'review')
  const plate = samples.find((s) => s.methodId === 'germs' && s.status === 'review')
  const fresh = samples.find((s) => s.methodId === 'water' && s.status === 'waiting') ?? samples.find((s) => s.status === 'waiting')

  const steps = [
    {
      title: 'The problem',
      text: 'Medicine labs still write results by hand. The month below holds honest mistakes and planted cheats. Each square is one lab sheet.',
      to: '/',
      spot: 'month',
    },
    {
      title: 'A sheet that looks perfect',
      text: 'On paper this sample passed. Follow the rows: the machine had already failed it once, and nobody wrote that down.',
      to: hidden ? `/samples/${hidden.id}` : '/samples',
      spot: 'hidden',
    },
    {
      title: 'The photo can count',
      text: 'The sheet says 2 colonies. The signed photo shows many more, and each one is circled.',
      to: plate ? `/samples/${plate.id}` : '/samples',
      spot: 'mismatch',
    },
    {
      title: 'Now try to cheat it',
      text: 'Do the bench work. Each weight prints a sticker. Leave one off, print your own, or peel it away and write any number you like.',
      to: fresh ? `/bench/${fresh.id}` : '/bench',
      spot: 'step',
    },
    {
      title: 'A person decides',
      text: 'The software never approves anything. A quality officer confirms or clears each problem, and signs with a PIN.',
      to: '/review',
      spot: 'decide',
    },
    {
      title: 'Try to cheat the database',
      text: 'Change a stored reading so it matches the paper. Then check the signatures.',
      to: '/boxes',
      spot: 'tamper',
    },
  ]
  const move = (to: number) => {
    setAt(to)
    sessionStorage.setItem('guide-step', String(to))
    go(steps[to].to)
  }
  const s = steps[Math.min(at, steps.length - 1)]
  const say = useToast()
  useEffect(() => void point(s.spot), [s.spot])
  const show = async () => {
    go(s.to)
    if (!(await point(s.spot))) say('That one has been dealt with. Start the practice lab again, from your name below the menu.', true)
  }

  return (
    <motion.section
      aria-label="Guided demo"
      drag
      dragMomentum={false}
      initial={{ opacity: 0, y: 20 }}
      animate={{ opacity: 1, y: 0 }}
      className="no-print glass fixed right-6 bottom-6 z-40 w-[340px] cursor-grab p-4 shadow-[0_24px_60px_-18px_rgb(22_35_31/.6)] active:cursor-grabbing"
    >
      <div className="flex items-start justify-between gap-3">
        <h2 className="text-lg font-semibold text-white">{s.title}</h2>
        <button onClick={onClose} aria-label="Close the guide" className="-m-1 rounded-md p-1 text-digit-dim hover:text-white">
          <X size={17} />
        </button>
      </div>
      <p className="mt-1 text-[15px] text-[#cfdad5]">{s.text}</p>
      <div className="mt-4 flex items-center gap-2">
        <div className="mr-auto flex gap-1.5" aria-label={`Step ${at + 1} of ${steps.length}`}>
          {steps.map((_, i) => (
            <button
              key={i}
              aria-label={`Go to step ${i + 1}`}
              onClick={() => move(i)}
              className={`h-2 rounded-full transition-all ${i === at ? 'w-5 bg-digit' : 'w-2 bg-glass-line hover:bg-digit-dim'}`}
            />
          ))}
        </div>
        <Button look="glass" disabled={at === 0} onClick={() => move(at - 1)} aria-label="Back">
          <ArrowLeft size={15} />
        </Button>
        <Button look="glass" onClick={show}>
          Show me
        </Button>
        <Button look="glass" disabled={at === steps.length - 1} onClick={() => move(at + 1)} aria-label="Next">
          <ArrowRight size={15} />
        </Button>
      </div>
    </motion.section>
  )
}
