import { AlertTriangle, CheckCircle2, Hammer, PackagePlus, Pause, Play, Route, UserRound, Wrench, X } from 'lucide-react'
import { AnimatePresence, motion } from 'motion/react'
import { Component, lazy, type ReactNode, Suspense, useEffect, useRef, useState } from 'react'
import { type Block, call, clock, colorOf, type Lab, labTime, type Note, type Order, span, useLab } from '../api'
import { Button, useTry } from '../ui'
import { NewOrder } from './NewOrder'

const Floor = lazy(() => import('../Floor'))

/** Some browsers can't draw in 3D. The rest of the page has to go on working. */
class NoDrawing extends Component<{ children: ReactNode }> {
  state = { failed: false }
  static getDerivedStateFromError = () => ({ failed: true })
  render = () =>
    this.state.failed ? (
      <p className="grid h-full place-items-center px-8 text-center text-soft">
        This browser can't draw the lab in 3D. The robot is still working, and the plan and the orders below are live.
      </p>
    ) : (
      this.props.children
    )
}

const speeds = [
  [30, 'Slow'],
  [90, 'Normal'],
  [300, 'Fast'],
] as const

export default function LabPage() {
  const lab = useLab()
  const [picked, setPicked] = useState<string | null>(null),
    [ordering, setOrdering] = useState(false),
    [answered, setAnswered] = useState('')
  const attempt = useTry()
  const station = lab.stations.find((s) => s.id === picked)
  const here = lab.tubes.filter((t) => t.at === picked && t.phase !== 'moving')
  const late = lab.orders.filter((o) => !o.over && o.ready && o.ready > o.due + 0.5).length

  return (
    <main className="mx-auto w-full max-w-[1500px] px-4 pt-5 pb-14 sm:px-6">
      <h1 className="text-2xl leading-tight font-semibold">A robot lab that plans its own day</h1>
      <p className="mt-1 mb-4 text-soft">
        The lab is made up, but the planning is real. Click a machine to break it, or add an order, and watch the plan change.
      </p>
      <div className="mb-4 flex flex-wrap items-center gap-x-7 gap-y-3">
        <LiveClock lab={lab} />
        <div className="flex items-center gap-2">
          <Button
            look="plain"
            onClick={() => attempt(() => call('/clock', { running: !lab.running }))}
            aria-label={lab.running ? 'Pause the lab' : 'Run the lab'}
          >
            {lab.running ? <Pause size={16} /> : <Play size={16} />}
            {lab.running ? 'Pause' : 'Run'}
          </Button>
          <div className="flex rounded-[10px] border border-line bg-white p-0.5" role="group" aria-label="Speed">
            {speeds.map(([v, t]) => (
              <button
                key={v}
                aria-pressed={lab.speed === v}
                onClick={() => attempt(() => call('/clock', { speed: v }))}
                className={`relative min-h-8 rounded-lg px-3 text-sm max-sm:min-h-10 ${lab.speed === v ? 'font-medium text-white' : 'text-soft hover:text-ink'}`}
              >
                {lab.speed === v && <motion.span layoutId="speed" className="absolute inset-0 rounded-lg bg-ink" />}
                <span className="relative">{t}</span>
              </button>
            ))}
          </div>
        </div>
        <dl className="flex gap-x-7 text-sm tabular-nums max-sm:gap-x-4">
          {[
            ['Finished', lab.finished],
            ['On time', lab.finished ? `${Math.round((lab.onTime / lab.finished) * 100)}%` : '-'],
            ['Signed records', lab.records],
            ['Orders running late', late],
          ].map(([k, v]) => (
            <div key={k}>
              <dt className="text-soft">{k}</dt>
              <dd className={`font-display text-xl leading-tight font-semibold ${k === 'Orders running late' && late ? 'text-bad' : ''}`}>
                {v}
              </dd>
            </div>
          ))}
        </dl>
        <Button className="ml-auto" onClick={() => setOrdering(true)}>
          <PackagePlus size={16} />
          New order
        </Button>
      </div>

      <div className="grid gap-4 xl:grid-cols-[minmax(0,1fr)_370px]">
        <section
          aria-label="Lab floor"
          className="relative h-[300px] overflow-hidden rounded-2xl border border-line bg-[#e4eae7] sm:h-[540px]"
        >
          <NoDrawing>
            <Suspense fallback={<div className="grid h-full place-items-center text-faint">Opening the lab</div>}>
              <Floor lab={lab} picked={picked} onPick={setPicked} />
            </Suspense>
          </NoDrawing>
          {lab.idle && (
            <p className="absolute inset-x-4 top-4 mx-auto w-fit rounded-2xl bg-ink px-4 py-1.5 text-center text-sm font-medium text-white">
              {lab.asks.length
                ? 'The robot has stopped. It needs your answer.'
                : 'Everything is done. Add an order to start the lab again.'}
            </p>
          )}
          <AnimatePresence>
            {station && (
              <motion.div
                key={station.id}
                onKeyDown={(e) => e.key === 'Escape' && setPicked(null)}
                initial={{ opacity: 0, y: -14 }}
                animate={{ opacity: 1, y: 0 }}
                exit={{ opacity: 0, y: -14 }}
                className="absolute top-4 left-4 z-10 w-72 rounded-xl border border-line bg-white p-4 shadow-[0_22px_50px_-22px_rgb(22_35_31/.5)]"
              >
                <div className="flex items-start justify-between">
                  <h2 className="text-lg font-semibold">{station.name}</h2>
                  <button
                    autoFocus
                    onClick={() => setPicked(null)}
                    aria-label="Close"
                    className="-mt-1.5 -mr-1.5 grid size-9 place-items-center rounded-lg text-soft hover:bg-ink/7 max-sm:size-10"
                  >
                    <X size={18} />
                  </button>
                </div>
                <ul className="mt-1 mb-3 max-h-36 space-y-1 overflow-y-auto text-sm">
                  {here.map((t) => (
                    <li key={t.id} className="flex items-center gap-2">
                      <span className="size-2.5 rounded-full" style={{ background: colorOf(t.recipe) }} />
                      <span className="font-mono">{t.name}</span>
                      <span className="ml-auto text-faint">
                        {t.phase === 'running'
                          ? `${span(Math.max(0, t.finishAt - lab.t))} left`
                          : t.phase === 'ready'
                            ? 'Ready to go'
                            : 'Waiting'}
                      </span>
                    </li>
                  ))}
                  {here.length === 0 && <li className="text-faint">Empty</li>}
                </ul>
                {station.down ? (
                  <p className="text-sm text-soft">The robot works around it. Once it's fixed, press "It's repaired" in the red box.</p>
                ) : (
                  <Button look="bad" className="w-full" onClick={() => attempt(() => call(`/stations/${station.id}/break`, {}))}>
                    <Hammer size={15} />
                    Break this machine
                  </Button>
                )}
              </motion.div>
            )}
          </AnimatePresence>
          <Legend lab={lab} />
        </section>

        <aside className="flex min-h-0 flex-col gap-4 xl:h-[540px]">
          <AnimatePresence initial={false}>
            {lab.asks.slice(0, 2).map((a) => (
              <motion.section
                key={a.id}
                layout
                initial={{ opacity: 0, x: 30 }}
                animate={{ opacity: 1, x: 0 }}
                exit={{ opacity: 0, x: 30 }}
                className="rounded-2xl border-2 border-bad bg-bad-bg p-4"
              >
                <h2 className="flex items-center gap-2 text-[17px] font-semibold text-[#8f1d17]">
                  {a.kind === 'repair' ? <Wrench size={17} /> : <UserRound size={17} />}
                  {a.title}
                </h2>
                <p className="mt-0.5 text-sm text-[#5c1d18]">{a.detail}</p>
                <div className="mt-3 flex flex-wrap gap-2">
                  {a.choices.map((c, i) => (
                    <Button
                      key={c}
                      look={i === 0 ? 'bad' : 'plain'}
                      disabled={answered === `${a.id} ${a.at}`}
                      onClick={async () => {
                        setAnswered(`${a.id} ${a.at}`)
                        if (!(await attempt(() => call(`/asks/${a.id}`, { answer: c })))) setAnswered('')
                      }}
                    >
                      {c}
                    </Button>
                  ))}
                </div>
              </motion.section>
            ))}
          </AnimatePresence>
          {lab.asks.length > 2 && <p className="text-sm text-bad">{lab.asks.length - 2} more waiting for a person</p>}
          <Thinking lab={lab} />
        </aside>
      </div>

      <Timeline lab={lab} />
      <div className="mt-4 grid gap-4 xl:grid-cols-[minmax(0,1fr)_370px]">
        <Orders orders={lab.orders} now={lab.t} />
        <section className="card p-5">
          <h2 className="mb-3 text-lg font-semibold">What happened</h2>
          <ul className="space-y-2.5">
            {lab.notes.slice(0, 8).map((n) => (
              <NoteLine key={n.id} n={n} />
            ))}
            {lab.notes.length === 0 && <li className="text-soft">Nothing unusual yet.</li>}
          </ul>
        </section>
      </div>
      <NewOrder open={ordering} onClose={() => setOrdering(false)} />
    </main>
  )
}

function LiveClock({ lab }: { lab: Lab }) {
  const ref = useRef<HTMLSpanElement>(null),
    live = useRef(lab)
  live.current = lab
  useEffect(() => {
    const i = setInterval(() => {
      if (ref.current) ref.current.textContent = clock(labTime(live.current))
    }, 120)
    return () => clearInterval(i)
  }, [])
  return (
    <p className="glass flex items-baseline gap-3 px-4 py-2">
      <span className="text-sm text-digit-dim">Lab time</span>
      <span ref={ref} className="digits text-2xl leading-none">
        {clock(lab.t)}
      </span>
    </p>
  )
}

const Legend = ({ lab }: { lab: Lab }) => {
  const seen = [...new Map(lab.orders.map((o) => [o.recipeId, o.name])).entries()]
  return (
    <ul className="absolute right-4 bottom-4 flex flex-wrap gap-x-4 rounded-lg bg-white/90 px-3 py-1.5 text-sm max-sm:left-4 max-sm:text-[13px]">
      {seen.map(([id, name]) => (
        <li key={id} className="flex items-center gap-1.5">
          <span className="size-2.5 rounded-full" style={{ background: colorOf(id) }} />
          {name}
        </li>
      ))}
      <li className="flex items-center gap-1.5">
        <span className="size-2.5 rounded-[3px] bg-bad" />
        Red cap: urgent
      </li>
    </ul>
  )
}

/** Shows the planner's last choice and the futures it turned down. */
function Thinking({ lab }: { lab: Lab }) {
  const attempt = useTry()
  const d = lab.decisions[0]
  const most = Math.max(1, ...(d?.options.map((o) => o.extra) ?? []))
  const ahead = lab.mode === 'ahead'
  return (
    <section className="glass flex min-h-0 flex-1 flex-col overflow-hidden p-4 max-xl:min-h-[380px] max-sm:min-h-[450px]">
      <h2 className="flex items-center gap-2 text-[17px] font-semibold text-white">
        <Route size={17} className="text-digit" />
        Why the robot did that
      </h2>
      <label className="mt-2 flex items-center gap-2 text-sm text-digit-dim">
        Planner
        <select
          value={lab.mode}
          onChange={(e) => attempt(() => call('/planner', { mode: e.target.value }))}
          className="min-h-8 flex-1 rounded-lg border border-glass-line max-sm:min-h-10 bg-glass-2 px-2 text-[#e6eeea]"
        >
          <option value="ahead">Looks ahead</option>
          <option value="urgent">Urgent first</option>
          <option value="queue">First come, first served</option>
        </select>
      </label>
      {ahead && d ? (
        <>
          <p className="mt-3 text-[15px] font-medium text-white">
            {d.text}. <span className="font-normal text-[#cfdad5]">{d.why}</span>
          </p>
          <p className="mt-1 text-sm text-digit-dim">
            At {clock(d.at)} it copied the lab {d.tried} times, tried a different move in each and played out the day.
          </p>
          <ul className="mt-3 space-y-2 overflow-y-auto">
            {d.options.map((o, i) => (
              <li key={i} className="text-[13px]">
                <span className="flex justify-between gap-2">
                  <span className={i === 0 ? 'text-digit' : 'text-[#cfdad5]'}>{o.text}</span>
                  <span className="shrink-0 font-mono text-digit-dim">{i === 0 ? 'best' : `+${o.extra}`}</span>
                </span>
                <span className="mt-0.5 block h-1 rounded bg-glass-line">
                  <span
                    className={`block h-1 rounded ${i === 0 ? 'bg-digit' : 'bg-[#ffb38a]'}`}
                    style={{ width: `${i === 0 ? 2 : Math.max(3, (o.extra / most) * 100)}%` }}
                  />
                </span>
              </li>
            ))}
          </ul>
          <p className="mt-auto pt-3 text-[13px] text-digit-dim">
            The numbers are extra waiting and lateness in minutes. Urgent work counts more.
          </p>
        </>
      ) : (
        <p className="mt-3 text-[15px] text-[#cfdad5]">
          {ahead
            ? 'Waiting for a moment with more than one possible move.'
            : 'This planner follows one simple rule, so there is nothing to explain. Switch back to "Looks ahead" to see it think.'}
        </p>
      )}
    </section>
  )
}

/** Left of the line is what happened. Right of it is what the planner expects, and it redraws when something breaks. */
function Timeline({ lab }: { lab: Lab }) {
  const from = lab.t - 90,
    to = lab.t + 210,
    wide = to - from
  const x = (t: number) => ((t - from) / wide) * 100
  const marks = Array.from({ length: 11 }, (_, i) => Math.ceil(from / 30) * 30 + i * 30).filter((m) => m < to - 4)
  // The hovered block is looked up again each time, so its times stay right and the text goes when the block does.
  const [over, setOver] = useState<{ station: string; tube: number; past: boolean } | null>(null)
  const about = (b: Block) => {
    const n = lab.names[b.tube]
    return `${n?.name}: ${clock(b.from)} to ${clock(b.to)}${n?.urgent ? ', urgent' : ''}`
  }
  const block =
    over && [...(over.past ? lab.past : []), ...lab.plan, ...lab.past].find((b) => b.station === over.station && b.tube === over.tube)
  return (
    <section className="card mt-4 p-5" aria-label="Plan for the next hours">
      <div className="mb-3 flex flex-wrap items-baseline justify-between gap-x-4">
        <h2 className="text-lg font-semibold">The plan</h2>
        <p className="text-sm text-soft tabular-nums max-sm:min-h-10">
          {block ? about(block) : 'Solid is done. Outlined is what the planner expects.'}
        </p>
      </div>
      <div className="relative">
        <div className="absolute inset-y-0 right-0 left-28 max-sm:left-22">
          {marks.map((m) => (
            <span key={m} className="absolute inset-y-0 border-l border-line" style={{ left: `${x(m)}%` }}>
              <span className={`absolute -bottom-5 -translate-x-1/2 font-mono text-[12px] text-faint ${m % 120 ? 'max-sm:hidden' : ''}`}>
                {clock(m)}
              </span>
            </span>
          ))}
          <span className="absolute -inset-y-1 z-10 w-0.5 bg-ink" style={{ left: `${x(lab.t)}%` }} />
        </div>
        {lab.stations.map((s) => {
          const blocks = [
            ...lab.past.filter((b) => b.station === s.id && b.to > from).map((b) => ({ ...b, past: true })),
            ...lab.plan.filter((b) => b.station === s.id && b.from < to).map((b) => ({ ...b, past: false })),
          ].sort((a, b) => a.from - b.from)
          const lanes: number[] = []
          const placed = blocks.map((b) => {
            let n = lanes.findIndex((end) => end <= b.from + 0.01)
            if (n < 0) {
              n = lanes.length
              lanes.push(0)
            }
            lanes[n] = b.to
            return { ...b, lane: n }
          })
          const rows = Math.max(1, lanes.length)
          return (
            <div key={s.id} className="flex items-center border-t border-line first:border-0">
              <span className={`w-28 shrink-0 text-sm max-sm:w-22 max-sm:text-[13px] ${s.down ? 'font-medium text-bad' : 'text-soft'}`}>
                {s.name}
              </span>
              <div className="relative h-9 flex-1 overflow-hidden">
                {placed.map((b, i) => {
                  const n = lab.names[b.tube],
                    color = colorOf(n?.recipe ?? '')
                  return (
                    <button
                      key={`${b.tube}-${placed.slice(0, i).filter((x) => x.tube === b.tube).length}`}
                      tabIndex={-1} // fifty stops on the way to the orders would be worse than none
                      aria-label={about(b)}
                      onMouseEnter={() => setOver(b)}
                      onMouseLeave={() => setOver(null)}
                      className="absolute rounded-[4px] border-[1.5px] transition-[left,width] duration-200"
                      style={{
                        left: `${Math.max(0, x(b.from))}%`,
                        width: `calc(${Math.min(100, x(b.to)) - Math.max(0, x(b.from))}% - 2px)`,
                        top: 5 + (b.lane * 26) / rows,
                        height: 26 / rows - (rows > 1 ? 1 : 0),
                        background: b.past ? color : `${color}26`,
                        borderColor: n?.urgent ? '#b3261e' : color,
                      }}
                    />
                  )
                })}
              </div>
            </div>
          )
        })}
      </div>
      <div className="h-5" />
    </section>
  )
}

function Orders({ orders, now }: { orders: Order[]; now: number }) {
  return (
    <section className="card p-5">
      <h2 className="mb-2 text-lg font-semibold">Orders</h2>
      <ul className="divide-y divide-line">
        {orders.map((o) => {
          const late = !o.held && o.ready !== undefined && o.ready !== null && o.ready > o.due + 0.5
          return (
            <li key={o.id} className="grid items-center gap-x-5 gap-y-1 py-3 sm:grid-cols-[minmax(0,1.2fr)_minmax(0,1fr)_150px]">
              <span>
                <span className="flex items-center gap-2 font-medium">
                  <span className="size-2.5 rounded-full" style={{ background: colorOf(o.recipeId) }} />
                  {o.name}
                  {o.urgent && <span className="rounded-full bg-bad px-2 text-[12px] font-medium text-white">Urgent</span>}
                </span>
                <span className="font-mono text-[13px] text-faint">
                  {o.id}, {o.batch}
                </span>
              </span>
              <span>
                <span className="flex justify-between text-sm">
                  <span className="text-soft">
                    {o.arrives > now
                      ? `Arrives ${clock(o.arrives)}`
                      : o.held
                        ? o.over
                          ? 'On hold'
                          : 'Being put on hold'
                        : o.over
                          ? 'Finished'
                          : 'In the lab'}
                  </span>
                  <span className="font-mono">
                    {o.done}/{o.total}
                  </span>
                </span>
                <span className="mt-1 block h-2 overflow-hidden rounded-full bg-ink/8">
                  <motion.span
                    className="block h-2 rounded-full"
                    style={{ background: colorOf(o.recipeId) }}
                    animate={{ width: `${(o.done / o.total) * 100}%` }}
                  />
                </span>
              </span>
              <span className={`text-right text-sm ${late ? 'font-medium text-bad' : 'text-soft'}`}>
                {o.ready === undefined || o.ready === null
                  ? 'No finish time yet'
                  : `${o.held ? 'Held' : o.over ? 'Done' : 'Ready about'} ${clock(o.ready)}`}
                <span className="block text-[13px]">{late ? `${span(o.ready! - o.due)} late` : `Due ${clock(o.due)}`}</span>
              </span>
            </li>
          )
        })}
      </ul>
    </section>
  )
}

const NoteLine = ({ n }: { n: Note }) => {
  const icon =
    n.kind === 'broke' ? (
      <AlertTriangle size={15} className="text-bad" />
    ) : n.kind === 'person' ? (
      <UserRound size={15} className="text-pen" />
    ) : n.kind === 'fix' ? (
      <Wrench size={15} className="text-warn" />
    ) : n.kind === 'done' ? (
      <CheckCircle2 size={15} className="text-ok" />
    ) : (
      <Route size={15} className="text-soft" />
    )
  return (
    <li className="flex gap-2.5 text-sm">
      <span className="mt-0.5">{icon}</span>
      <span className="flex-1">{n.text}</span>
      <span className="font-mono text-[13px] text-faint">{clock(n.at)}</span>
    </li>
  )
}
