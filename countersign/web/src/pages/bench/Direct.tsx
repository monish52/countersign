import { Check, FileText } from 'lucide-react'
import { AnimatePresence, motion } from 'motion/react'
import { useEffect, useRef, useState } from 'react'
import { Link } from 'react-router-dom'
import { type BoxEvent, type BoxLive, queries, refOf, type SampleFull, send, type Step } from '../../api'
import { Button, useToast } from '../../ui'
import { Finish, Sent } from './Finish'
import type { Act, Raw } from './parts'
import { ReadingList } from './Readings'
import { Display } from './stations/Display'
import { Hplc } from './stations/Hplc'
import { LeakTester } from './stations/LeakTester'
import { PlateLabel, PlateScan } from './stations/Plate'
import { Probe } from './stations/Probe'
import { Sampler } from './stations/Sampler'
import { PlateCam } from './PlateCam'
import { Scale } from './Scale'
import { Scanner } from './Scanner'
import { TypeIn } from './TypeIn'

/** The reading itself moves the page on, once the server has it. */
const stay = () => {}

/** A test without paper. The machines give the readings, and the analyst checks them and signs. */
export function Direct({ d, live, act, raw }: { d: SampleFull; live: BoxLive | null; act: Act; raw: Raw }) {
  const id = d.sample.id
  const say = useToast()
  const mine = (s: Step) => d.events.filter((e) => e.step === s.key && e.type === s.eventType)
  const typed = (s: Step) => d.direct!.typed.filter((t) => t.step === s.key)
  const done = (s: Step) =>
    mine(s).some((e) => s.eventType === 'scan' || s.eventType === 'plate_label' || d.direct!.used.includes(refOf(e))) || typed(s).length > 0
  const first = d.method.steps.find((s) => !done(s))?.key ?? null
  const [at, setAt] = useState(first)
  const current = d.method.steps.find((s) => s.key === at) ?? d.method.steps.find((s) => s.key === first)
  const finished = !!d.sample.finishedAt

  // When a reading arrives for the step on screen, it stays for a moment so people can see it, and then the next step opens.
  const count = current ? mine(current).length + typed(current).length : 0
  const before = useRef({ at: current?.key, count })
  useEffect(() => {
    const arrived = before.current.at === current?.key && count > before.current.count
    before.current = { at: current?.key, count }
    if (!arrived) return
    setAt(current!.key)
    if (current!.eventType === 'display') return // the person says first whether the camera read it right
    const t = setTimeout(() => setAt(first), 1300)
    return () => clearTimeout(t)
  }, [current?.key, count, first]) // eslint-disable-line react-hooks/exhaustive-deps

  // One box serves every screen, so it has to know whose turn it is. This page picks a word for itself, and the box repeats it.
  const [by] = useState(() => Math.random().toString(36).slice(2, 12))
  const busy = !finished && !!live?.bench && live.bench !== by
  // Tells the box what the next number is for. Without this a reading would arrive with no step.
  const take = () => {
    if (current && !finished) void act('work', { sampleId: id, step: current.key, type: current.eventType, by })
  }
  // The bench is taken only while nobody else has it: somebody may be waiting for a number to settle. This also tells a box that
  // was started again and forgot everything.
  useEffect(() => {
    if (live && !busy) take()
  }, [current?.key, finished, !live, busy]) // eslint-disable-line react-hooks/exhaustive-deps
  // When one page closes and the next opens, the bench looks taken for a moment. That is not worth a message.
  const [taken, setTaken] = useState(false)
  useEffect(() => {
    const t = setTimeout(() => setTaken(busy), busy ? 900 : 0)
    return () => clearTimeout(t)
  }, [busy])
  // Once the test is signed or this page is closed, a reading must not land on it any more.
  useEffect(() => {
    const free = () => void act('work', { sampleId: null, step: null, by })
    if (finished) free()
    addEventListener('pagehide', free)
    return () => {
      removeEventListener('pagehide', free)
      free()
    }
  }, [finished]) // eslint-disable-line react-hooks/exhaustive-deps

  const change = async (method: 'PUT' | 'DELETE', path: string, body?: unknown) => {
    try {
      await send(method, `/samples/${id}/${path}`, body)
      await queries.invalidateQueries()
      return true
    } catch (e) {
      say((e as Error).message, true)
      return false
    }
  }
  const doNotUse = (e: BoxEvent, reason: string) => change('PUT', `readings/${e.boxId}/${e.seq}/not-used`, { reason })
  const station = { id, act, raw, live, by }

  const warmSince = d.events.findLast((e) => e.step === d.method.warming?.from)?.at

  return (
    <div className="mt-5 grid grid-cols-[minmax(0,1fr)] gap-5 lg:grid-cols-[320px_minmax(0,1fr)]">
      {taken && (
        <div
          role="alert"
          className="flex flex-wrap items-center justify-between gap-3 rounded-xl bg-warn-bg px-4 py-3 text-warn lg:col-span-2"
        >
          <p>Another test has the bench, so a reading would go there.</p>
          <Button onClick={take}>Use the bench for this test</Button>
        </div>
      )}
      {live && !live.online && !finished && (
        <p role="status" className="rounded-xl bg-warn-bg px-4 py-3 text-warn lg:col-span-2">
          {live.waiting > 0
            ? 'The box has recorded it, but it has no network. Plug the cable back in and it will show here.'
            : 'The box has no network. It still records, but nothing new shows here until you plug the cable back in.'}
        </p>
      )}
      <ol className="space-y-2">
        {d.method.steps.map((s, i) => {
          const here = !finished && s.key === current?.key
          return (
            <li key={s.key} className={`rounded-xl border transition-colors ${here ? 'border-ink bg-white' : 'border-line bg-card'}`}>
              <button
                onClick={() => setAt(s.key)}
                disabled={finished}
                aria-current={here ? 'step' : undefined}
                data-guide={here ? 'step' : undefined}
                className="flex w-full items-start gap-3 rounded-xl px-3.5 py-3 text-left enabled:hover:bg-white"
              >
                <span
                  className={`mt-0.5 grid size-6 shrink-0 place-items-center rounded-full text-[13px] font-medium ${done(s) ? 'bg-ok text-white' : 'bg-ink/8 text-soft'}`}
                >
                  {done(s) ? <Check size={14} /> : i + 1}
                </span>
                <span className="min-w-0">
                  <span className="block font-medium">{s.label}</span>
                  {!done(s) && <span className="block text-sm text-soft">{s.help}</span>}
                </span>
              </button>
              <ReadingList
                step={s}
                d={d}
                readings={mine(s)}
                locked={finished}
                onDoNotUse={doNotUse}
                onUseAgain={(e) => change('DELETE', `readings/${e.boxId}/${e.seq}/not-used`)}
              />
            </li>
          )
        })}
        <li className="pt-1 text-sm text-soft">
          {d.method.onPaper && !finished && d.events.length === 0 && (
            <button onClick={() => change('PUT', 'paper', { on: true })} className="flex items-center gap-1.5 hover:text-ink">
              <FileText size={14} />
              Keep this test on paper instead
            </button>
          )}
        </li>
      </ol>
      <AnimatePresence mode="wait" initial={false}>
        <motion.div
          key={finished ? 'sent' : (current?.key ?? 'finish')}
          initial={{ opacity: 0, x: 14 }}
          animate={{ opacity: 1, x: 0 }}
          exit={{ opacity: 0, x: -14 }}
          transition={{ duration: 0.16 }}
        >
          {finished ? (
            <Sent d={d} />
          ) : !current ? (
            <Finish d={d} onDoNotUse={doNotUse} />
          ) : (
            <>
              {current.eventType === 'plate_label' && <PlateLabel {...station} step={current} product={d.sample.product} />}
              {current.eventType === 'scan' && d.method.warming && <PlateScan {...station} step={current} product={d.sample.product} />}
              {current.eventType === 'scan' && !d.method.warming && <Scanner id={id} act={act} step={current} next={stay} />}
              {current.eventType === 'weight' && <Scale {...station} step={current} next={stay} byItself />}
              {current.eventType === 'value' && <Probe {...station} step={current} />}
              {current.eventType === 'display' && (
                <Display
                  {...station}
                  step={current}
                  arrived={(e) => d.events.some((x) => refOf(x) === refOf(e))}
                  onWrong={(e) => doNotUse(e, 'The camera misread it')}
                  onRight={() => setAt(first)}
                />
              )}
              {current.eventType === 'file' && <LeakTester {...station} step={current} limit={d.method.limit} again={count > 0} />}
              {current.eventType === 'run' &&
                (d.method.warming ? <Sampler {...station} step={current} /> : <Hplc {...station} step={current} method={d.method} />)}
              {current.eventType === 'photo' && (
                <PlateCam
                  id={id}
                  act={act}
                  step={current}
                  next={stay}
                  onCounted={stay}
                  warmFrom={warmSince}
                  minHours={d.method.warming?.minHours}
                />
              )}
              {current.eventType !== 'scan' && current.eventType !== 'plate_label' && !done(current) && (
                <TypeIn key={current.key} step={current} onType={(value) => change('PUT', `typed/${current.key}`, { value })} />
              )}
            </>
          )}
        </motion.div>
      </AnimatePresence>
      <p className="text-sm text-soft lg:col-span-2">
        <Link to={`/samples/${id}`} className="text-pen underline-offset-2 hover:underline">
          See everything recorded for this test
        </Link>
      </p>
    </div>
  )
}
