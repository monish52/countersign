import { ArrowLeft, ArrowRight, Check, PenLine } from 'lucide-react'
import { AnimatePresence, motion } from 'motion/react'
import { useState } from 'react'
import { Link } from 'react-router-dom'
import { type BoxEvent, clock, num, type SampleFull, type Step, stickersIn, useBox, useGet, useMe, useSetup } from '../../api'
import { Button, Loading, Page, useToast } from '../../ui'
import { NotYours } from '../../HandOver'
import { BoxStrip } from './BoxStrip'
import { Direct } from './Direct'
import { Machine } from './Machine'
import { PlateCam } from './PlateCam'
import { Scale } from './Scale'
import { Scanner } from './Scanner'
import { Printed } from './Stickers'
import { Write } from './Write'

export function Work({ id }: { id: string }) {
  const { data: d, error } = useGet<SampleFull>(`/samples/${id}`)
  const setup = useSetup()
  const me = useMe()
  const box = useBox(setup?.boxUrl)
  const [local, setLocal] = useState<BoxEvent[]>([])
  const [at, setAt] = useState<string | null>(null)
  const [writing, setWriting] = useState(false)
  const [counted, setCounted] = useState<number | null>(null)
  const say = useToast()
  if (!d || !setup || !me) return <Loading error={error} />

  const events = [...d.events, ...local.filter((l) => !d.events.some((e) => e.seq === l.seq && e.boxId === l.boxId))].sort(
    (a, b) => a.seq - b.seq,
  )
  const locked = d.sample.status === 'approved' || d.sample.status === 'rejected'
  const doneFor = (s: Step) => events.filter((e) => e.step === s.key && e.type === s.eventType)
  // Nothing is current once every step is done, unless someone goes back to repeat one.
  const current = d.method.steps.find((s) => s.key === at) ?? d.method.steps.find((s) => doneFor(s).length === 0)
  const act = async (path: string, v?: unknown) => {
    try {
      const got = await box.ask(path, v)
      if (got.length) setLocal((l) => [...l, ...got])
      return got[0] ?? null
    } catch (x) {
      say((x as Error).message, true)
      return null
    }
  }

  return (
    <Page
      title={
        <span className="flex flex-wrap items-center gap-3">
          {d.method.name}
          <span className="font-mono text-lg font-normal text-faint">{id}</span>
        </span>
      }
      lead={`${d.sample.product}, ${d.sample.batch}. ${d.method.plain}`}
      actions={
        writing && (
          <Button look="plain" onClick={() => setWriting(false)}>
            <ArrowLeft size={15} />
            Back to the bench
          </Button>
        )
      }
    >
      {!writing && (
        <BoxStrip
          live={box.live}
          onNetwork={(on) => act('network', { on })}
          onPrinter={d.sample.onPaper ? (on) => act('printer', { on }) : undefined}
        />
      )}
      {locked ? (
        <p className="card mt-5 p-6 text-soft">
          This sample is signed off, so the bench is closed for it.{' '}
          <Link to={`/samples/${id}`} className="text-pen underline">
            See the record
          </Link>
        </p>
      ) : !d.sample.onPaper && me.id !== d.sample.analystId && !d.sample.finishedAt ? (
        <NotYours name={d.analyst} />
      ) : !d.sample.onPaper ? (
        <Direct d={d} live={box.live} act={act} raw={box.raw} by={box.by} />
      ) : writing ? (
        <Write d={d} events={events} counted={counted} claude={setup.claude} act={act} />
      ) : (
        <div className="mt-5 grid grid-cols-[minmax(0,1fr)] gap-5 lg:grid-cols-[290px_minmax(0,1fr)]">
          <ol className="space-y-2">
            {d.method.steps.map((s, i) => {
              const done = doneFor(s),
                here = s.key === current?.key
              return (
                <li key={s.key}>
                  <button
                    onClick={() => setAt(s.key)}
                    aria-current={here ? 'step' : undefined}
                    data-guide={here ? 'step' : undefined}
                    className={`flex w-full items-start gap-3 rounded-xl border px-3.5 py-3 text-left transition-colors ${here ? 'border-ink bg-white' : 'border-line bg-card hover:border-ink/40'}`}
                  >
                    <span
                      className={`mt-0.5 grid size-6 shrink-0 place-items-center rounded-full text-[13px] font-medium ${done.length ? 'bg-ok text-white' : 'bg-ink/8 text-soft'}`}
                    >
                      {done.length ? <Check size={14} /> : i + 1}
                    </span>
                    <span className="min-w-0">
                      <span className="block font-medium">{s.label}</span>
                      {done.length ? (
                        done.map((e) => (
                          <span key={e.seq} className="block font-mono text-[13px] text-soft">
                            {clock(e.at)}
                            {e.value !== undefined && e.value !== null
                              ? `  ${num(e.value, s.unit === 'g' ? 4 : s.unit === 'mg' ? 2 : s.unit === '%' ? 1 : 0)} ${e.unit ?? s.unit}`
                              : ''}{' '}
                            #{e.seq}
                          </span>
                        ))
                      ) : (
                        <span className="block text-sm text-faint">{s.help}</span>
                      )}
                    </span>
                  </button>
                </li>
              )
            })}
            <li>
              <button
                onClick={() => setWriting(true)}
                aria-current={current ? undefined : 'step'}
                className={`flex w-full items-center gap-3 rounded-xl border px-3.5 py-3 text-left transition-colors ${current ? 'border-line bg-card hover:border-ink/40' : 'border-ink bg-white'}`}
              >
                <span className="grid size-6 shrink-0 place-items-center rounded-full bg-ink/8 text-[13px] font-medium text-soft">
                  {d.method.steps.length + 1}
                </span>
                <span className="font-medium">Write the sheet</span>
              </button>
            </li>
            <Printed stickers={stickersIn(events, d.method)} />
          </ol>
          <AnimatePresence mode="wait" initial={false}>
            <motion.div
              key={current?.key ?? 'done'}
              initial={{ opacity: 0, x: 14 }}
              animate={{ opacity: 1, x: 0 }}
              exit={{ opacity: 0, x: -14 }}
              transition={{ duration: 0.16 }}
            >
              {!current && <BenchDone onWrite={() => setWriting(true)} />}
              {current?.eventType === 'scan' && <Scanner id={id} step={current} act={act} next={() => setAt(null)} />}
              {current?.eventType === 'weight' && <Scale id={id} step={current} live={box.live} act={act} next={() => setAt(null)} />}
              {current?.eventType === 'photo' && (
                <PlateCam id={id} step={current} act={act} onCounted={setCounted} next={() => setAt(null)} />
              )}
              {current?.eventType === 'run' && (
                <Machine id={id} step={current} method={d.method} act={act} runs={doneFor(current).length} />
              )}
            </motion.div>
          </AnimatePresence>
        </div>
      )}
    </Page>
  )
}

/** Every step has a signed record. There is one thing left to do, so there is one button. */
const BenchDone = ({ onWrite }: { onWrite: () => void }) => (
  <section className="card grid min-h-[340px] place-items-center p-8 text-center">
    <div>
      <span className="mx-auto grid size-12 place-items-center rounded-full bg-ok text-white">
        <Check size={24} />
      </span>
      <h2 className="mt-4 text-2xl font-semibold">The bench work is done</h2>
      <p className="mx-auto mt-1 mb-5 max-w-[46ch] text-soft">
        The box signed every step. Now write the results on the lab sheet, honestly or not.
      </p>
      <Button onClick={onWrite} className="min-h-11 px-6">
        <PenLine size={16} />
        Write the sheet
        <ArrowRight size={16} />
      </Button>
      <p className="mt-4 text-sm text-faint">To repeat a step, choose it in the list.</p>
    </div>
  </section>
)
