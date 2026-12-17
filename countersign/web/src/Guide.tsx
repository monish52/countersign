import { ArrowLeft, ArrowRight, X } from 'lucide-react'
import { motion } from 'motion/react'
import { useEffect, useRef, useState } from 'react'
import { useLocation, useNavigate } from 'react-router-dom'
import { type SampleLine, useGet } from './api'
import { Button, useToast } from './ui'

/** Scrolls to the thing a step talks about and draws a ring round it. The page may still be loading, so it waits a little. */
async function point(spot: string) {
  for (let i = 0; i < 40; i++) {
    const it = document.querySelector(`[data-guide="${spot}"]`)
    if (it) {
      await new Promise((r) => setTimeout(r, 500)) // the rows slide in first
      // On a small screen the guide lies over the bottom of the page, so the middle is the middle of what is left.
      const covered = innerWidth < 1024 ? (document.querySelector<HTMLElement>('[data-guide-card]')?.offsetHeight ?? 0) : 0
      const box = it.getBoundingClientRect()
      scrollBy({ top: box.top - Math.max(24, (innerHeight - covered - box.height) / 2), behavior: 'smooth' })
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
  // On these pages the buttons a step talks about are on the right, so the card keeps to the left.
  const left = /^\/(bench|review)/.test(useLocation().pathname)
  const all = useGet<SampleLine[]>('/samples').data
  const samples = all ?? []
  // A test keeps its problems after a person has decided them, so these two can still be shown then.
  const caught = (method: string, problems: number) =>
    samples.find((s) => s.methodId === method && s.openCount + s.confirmedCount >= problems)
  const page = (kind: string, s?: SampleLine) => (s ? `/${kind}/${s.id}` : `/${kind}`)
  const glove = caught('leak', 1)
  const missing = caught('air-plate', 4)
  // The plate that is ready to count has four records behind it. One that only has a label was never collected.
  const plate = samples.find((s) => s.methodId === 'air-plate' && s.status === 'testing' && s.eventCount > 3)

  const steps = [
    {
      title: 'A month in the lab',
      text: 'Most readings here came straight from a machine, so nobody could mistype them. Each square is one test. The red ones had a problem.',
      to: '/',
      spot: 'month',
    },
    {
      title: 'The result nobody mentioned',
      text: 'This glove failed its leak test, then passed on a second try. Only the pass was used, and nobody said why. Both are kept here.',
      to: page('samples', glove),
      gone: !glove,
      spot: 'left-out',
    },
    {
      title: 'A plate that was never in the room',
      text: 'Somebody typed a count for this plate. But nobody collected it, and no camera saw it. US inspectors described a case like this at a real factory.',
      to: page('samples', missing),
      gone: !missing,
      spot: 'problem',
    },
    {
      title: 'Do a test yourself',
      text: 'This plate has been warm for three days and is ready to count. Photograph it and sign. You type nothing but your PIN.',
      to: page('bench', plate),
      gone: !plate,
      spot: 'step',
    },
    {
      title: 'A person decides',
      text: 'The software never approves anything. A quality officer confirms or clears each problem, and signs with a PIN.',
      to: '/review',
      spot: 'decide',
    },
    {
      title: 'Try to change the past',
      text: 'Change a stored reading, as somebody with the database password could. Then check the signatures.',
      to: '/boxes',
      spot: 'tamper',
    },
  ]
  const move = (to: number) => {
    setAt(to)
    sessionStorage.setItem('guide-step', String(to))
    if (!steps[to].gone) go(steps[to].to)
  }
  const s = steps[Math.min(at, steps.length - 1)]
  const done = all !== undefined && s.gone // somebody already decided this one, or finished the test
  const say = useToast()
  const [looking, setLooking] = useState(false)
  const room = useRef<HTMLDivElement>(null)
  useEffect(() => void point(s.spot), [s.spot])
  const finish = () => {
    sessionStorage.removeItem('guide-step')
    onClose()
    say('That is the tour. The practice lab is yours: do any test you like, and try to cheat it.')
  }
  const show = async () => {
    go(s.to)
    setLooking(true)
    const there = await point(s.spot)
    setLooking(false)
    if (!there) say('That one has been dealt with. Start the practice lab again, from your name below the menu.', true)
  }

  return (
    <div ref={room} className="no-print pointer-events-none fixed inset-2 z-40">
      <motion.section
        key={left ? 'left' : 'right'}
        aria-label="Guided demo"
        data-guide-card
        drag
        dragConstraints={room}
        dragElastic={0}
        dragMomentum={false}
        initial={{ opacity: 0, y: 20 }}
        animate={{ opacity: 1, y: 0 }}
        className={`glass pointer-events-auto absolute ${left ? 'left-[84px] lg:left-[232px]' : 'right-4'} bottom-4 w-[360px] cursor-grab p-4 max-sm:right-0 max-sm:left-auto max-sm:bottom-0 max-sm:w-[calc(100vw-84px)] shadow-[0_24px_60px_-18px_rgb(22_35_31/.6)] active:cursor-grabbing`}
      >
        <div className="flex items-start justify-between gap-3">
          <h2 className="text-lg font-semibold text-white">{s.title}</h2>
          <button
            onClick={onClose}
            aria-label="Close the guide"
            className="-m-2 rounded-md p-2 text-digit-dim hover:text-white max-sm:-m-3 max-sm:p-3"
          >
            <X size={17} />
          </button>
        </div>
        <p className="mt-1 text-[15px] text-[#cfdad5]">{s.text}</p>
        {done && (
          <p className="mt-2 text-[15px] text-digit">
            This one is already finished. Go to the next step, or start the practice lab again from your name below the menu.
          </p>
        )}
        <div className="mt-4 flex items-center gap-1.5">
          <span className="mr-auto text-sm text-digit-dim sm:hidden">
            {at + 1} of {steps.length}
          </span>
          <div role="group" className="mr-auto flex max-sm:hidden" aria-label={`Step ${at + 1} of ${steps.length}`}>
            {steps.map((_, i) => (
              <button
                key={i}
                aria-label={`Go to step ${i + 1}`}
                aria-current={i === at ? 'step' : undefined}
                onClick={() => move(i)}
                className="group py-3.5 pr-1.5"
              >
                <span
                  className={`block h-2 rounded-full transition-all ${i === at ? 'w-5 bg-digit' : 'w-2 bg-digit-dim/55 group-hover:bg-digit-dim'}`}
                />
              </button>
            ))}
          </div>
          <Button look="glass" className="max-sm:min-h-10" disabled={at === 0} onClick={() => move(at - 1)} aria-label="Back">
            <ArrowLeft size={15} />
          </Button>
          <Button look="glass" className="max-sm:min-h-10" busy={looking} disabled={done || !all} onClick={show}>
            Show me
          </Button>
          {at < steps.length - 1 ? (
            <Button look="glass" className="max-sm:min-h-10" onClick={() => move(at + 1)} aria-label="Next">
              <ArrowRight size={15} />
            </Button>
          ) : (
            <Button look="glass" className="max-sm:min-h-10" onClick={finish}>
              Finish
            </Button>
          )}
        </div>
      </motion.section>
    </div>
  )
}
