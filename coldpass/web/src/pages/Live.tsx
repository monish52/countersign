import { ArrowRight, BellRing, Check, FastForward, Pause, Play, Siren, Unplug, Wrench, X } from 'lucide-react'
import { AnimatePresence, motion } from 'motion/react'
import { useEffect, useRef, useState, type ReactNode } from 'react'
import { Link } from 'react-router-dom'
import {
  bags,
  call,
  clock,
  type Cold,
  date,
  daysText,
  groups,
  type Network,
  percent,
  type Plan,
  rupees,
  siteName,
  span,
  useNetwork,
} from '../api'
import CityMap from '../CityMap'
import { BagIcon, levelOf, TempChart } from '../parts'
import { Button, Dialog, useTry } from '../ui'

export default function Live() {
  const n = useNetwork()
  const [picked, setPicked] = useState<string | null>(null),
    [asking, setAsking] = useState(false)
  const side = useRef<HTMLElement>(null)
  const trip = n.trips.find((t) => t.box.id === picked),
    site = n.sites.find((s) => s.id === picked)
  if (picked && !trip && !site) setPicked(null) // the box arrived, and its name will be used again
  return (
    <main className="mx-auto grid w-full max-w-[1480px] items-start gap-5 px-6 pt-5 pb-10 lg:grid-cols-[minmax(0,1fr)_410px]">
      <header className="lg:col-span-2">
        <h1 className="text-2xl font-semibold">Five blood sites, one shared stock</h1>
        <p className="mt-1 max-w-[92ch] text-soft">
          Coldpass moves bags to where they will be used, and signs a record showing each one stayed cold.{' '}
          <b className="font-medium text-ink">We built it to find out what saves the most blood.</b> The answer was sharing the stock, more
          than proving the cold.{' '}
          <Link to="/worth-it" className="text-pen underline">
            See the numbers
          </Link>
          . To try it, approve a suggested move and click its box on the map.
        </p>
      </header>
      <div className="min-w-0 space-y-4">
        <TimeBar n={n} />
        <CityMap network={n} picked={picked} onPick={(id) => setPicked(id === picked ? null : id)} />
        <p className="text-sm text-soft">
          <span className="mr-4 inline-flex items-center gap-1.5">
            <span className="size-2.5 rounded-full bg-[#9c1f33]" />
            Red cells
          </span>
          <span className="mr-4 inline-flex items-center gap-1.5">
            <span className="size-2.5 rounded-full bg-[#c98f12]" />
            Platelets
          </span>
          Click a site or a moving box to look inside it.
        </p>
        <Counters n={n} />
      </div>
      <aside ref={side} className="scroll-mt-20 space-y-4">
        <AnimatePresence mode="wait" initial={false}>
          {trip ? (
            <Panel key={trip.box.id} onClose={() => setPicked(null)}>
              <BoxPanel id={trip.box.id} />
            </Panel>
          ) : site ? (
            <Panel key={site.id} onClose={() => setPicked(null)}>
              <SitePanel id={site.id} />
            </Panel>
          ) : null}
        </AnimatePresence>
        <AnimatePresence initial={false}>
          {n.emergency && (!n.emergency.done || n.t - n.emergency.done < 120) && <EmergencyCard key="emergency" n={n} />}
          {n.alarms.map((a) => (
            <AlarmCard key={a.id} n={n} id={a.id} />
          ))}
          {n.held.length > 0 && <HeldCard key="held" n={n} />}
        </AnimatePresence>
        <Plans n={n} />
        <Button look="bad" className="min-h-11 w-full" onClick={() => setAsking(true)} disabled={!!n.emergency && !n.emergency.done}>
          <Siren size={17} />
          {n.emergency && !n.emergency.done ? 'One emergency is already open' : 'A hospital has an emergency'}
        </Button>
        <section className="card p-4">
          <h2 className="mb-2 text-lg font-semibold">What happened</h2>
          <ul className="space-y-2">
            <AnimatePresence initial={false}>
              {n.notes.slice(0, 8).map((x) => (
                <motion.li
                  key={x.id}
                  layout
                  initial={{ opacity: 0 }}
                  animate={{ opacity: 1 }}
                  className="grid grid-cols-[44px_minmax(0,1fr)] gap-2 text-sm"
                >
                  <span className="font-mono text-[13px] text-faint">{clock(n, x.at)}</span>
                  <span className={x.kind === 'bad' ? 'text-bad' : ''}>{x.text}</span>
                </motion.li>
              ))}
            </AnimatePresence>
          </ul>
        </section>
      </aside>
      <EmergencyDialog
        open={asking}
        onClose={() => setAsking(false)}
        onSent={() => side.current?.scrollIntoView({ behavior: 'smooth' })}
        n={n}
      />
    </main>
  )
}

function TimeBar({ n }: { n: Network }) {
  const attempt = useTry()
  const paces = [
    [0, 'Auto'],
    [2, 'Slow'],
    [10, 'Fast'],
    [60, 'Very fast'],
  ] as const
  return (
    <div className="glass flex flex-wrap items-center gap-x-5 gap-y-2 px-4 py-2.5">
      <button
        onClick={() => attempt(() => call('/clock', { running: !n.running }))}
        aria-label={n.running ? 'Pause' : 'Play'}
        className="grid size-9 place-items-center rounded-full bg-digit text-ink hover:bg-white"
      >
        {n.running ? <Pause size={17} /> : <Play size={17} className="ml-0.5" />}
      </button>
      <span>
        <span className="digits text-2xl">{clock(n, n.t)}</span> <span className="text-sm text-digit-dim">{date(n, n.t)}</span>
      </span>
      <div role="group" aria-label="Speed" className="flex items-center gap-1 rounded-lg bg-glass-2 p-1">
        <FastForward size={15} className="mx-1 text-digit-dim" />
        {paces.map(([v, t]) => (
          <button
            key={v}
            aria-pressed={n.speed === v}
            onClick={() => attempt(() => call('/clock', { speed: v }))}
            className={`rounded-md px-2.5 py-1 text-sm max-sm:min-h-10 ${n.speed === v ? 'bg-digit text-ink' : 'text-[#cfdad5] hover:bg-glass'}`}
          >
            {t}
          </button>
        ))}
      </div>
      <span className="ml-auto text-sm text-digit-dim">
        <span className="digits">{n.records.toLocaleString('en-IN')}</span> signed records
      </span>
    </div>
  )
}

function Panel({ children, onClose }: { children: ReactNode; onClose: () => void }) {
  const ref = useRef<HTMLElement>(null)
  // On a narrow screen it opens below the map, where nobody would see it.
  useEffect(() => {
    ref.current?.scrollIntoView({ block: 'nearest', behavior: 'smooth' })
  }, [])
  return (
    <motion.section
      ref={ref}
      initial={{ opacity: 0, y: 10 }}
      animate={{ opacity: 1, y: 0 }}
      exit={{ opacity: 0, y: 6 }}
      transition={{ duration: 0.16 }}
      className="card relative scroll-my-20 border-pen! p-5"
    >
      <button onClick={onClose} aria-label="Close" className="absolute top-4 right-4 rounded-lg p-1.5 text-soft hover:bg-ink/7">
        <X size={17} />
      </button>
      {children}
    </motion.section>
  )
}

function BoxPanel({ id }: { id: string }) {
  const n = useNetwork(),
    attempt = useTry()
  const t = n.trips.find((x) => x.box.id === id)
  if (!t) return null
  const b = t.box,
    go = (what: string) => attempt(() => call(`/colds/${id}/${what}`, {}))
  const why = {
    supply: 'Morning supply',
    rescue: 'Saving bags that would expire',
    shortage: 'Filling a shortage',
    urgent: 'Urgent request',
    return: 'Sent back',
  }[t.why]
  return (
    <div className="space-y-4">
      <div>
        <h2 className="text-xl font-semibold">{b.name}</h2>
        <p className="text-soft">
          {why}. {bags(t.bags)} from {siteName(n, t.from)} to {siteName(n, t.to)},{' '}
          {n.t < t.leaves ? `leaving in ${span(t.leaves - n.t)}` : `arriving in ${span(t.arrives - n.t)}`}.
        </p>
        <p className="mt-3 text-sm">
          {b.hot > 0 ? (
            <span className="text-bad">Too warm for {span(b.hot)}. After 30 minutes a person must decide.</span>
          ) : t.gap > 0 ? (
            <span className="text-warn">{span(t.gap)} with no reading. After 10 minutes the bags are held.</span>
          ) : (
            <span className="text-ok">Full proof so far.</span>
          )}
        </p>
        <div className="mt-4 flex flex-wrap gap-2">
          {b.fault || b.sensorOff ? (
            <Button onClick={() => go('answer')}>
              <Check size={15} />
              {b.fault ? 'Close the lid' : 'Plug the sensor in'}
            </Button>
          ) : (
            <>
              <Button look="plain" onClick={() => go('open')}>
                Open the lid
              </Button>
              <Button look="plain" onClick={() => go('unplug')}>
                <Unplug size={15} />
                Unplug the sensor
              </Button>
            </>
          )}
        </div>
      </div>
      <div className="glass p-4">
        <div className="mb-2 flex items-baseline justify-between">
          <span className={`font-mono text-3xl ${b.sensorOff ? 'text-[#ffb38a]' : b.temp > b.top ? 'text-[#ff8d7f]' : 'text-digit'}`}>
            {b.sensorOff ? 'NO SIGNAL' : `${b.temp.toFixed(1)} °C`}
          </span>
          <span className="text-sm text-digit-dim">{b.fault ? 'Lid open' : 'Locked'}</span>
        </div>
        <TempChart
          dark
          height={110}
          readings={t.trail.map(([at, value], i) => ({ at, value, seq: i, signed: true }))}
          top={b.top}
          from={t.leaves - 10}
          to={Math.max(n.t, t.leaves)}
          label={(x) => clock(n, x)}
        />
      </div>
    </div>
  )
}

function SitePanel({ id }: { id: string }) {
  const n = useNetwork()
  const s = n.sites.find((x) => x.id === id)!
  return (
    <div>
      <h2 className="text-xl font-semibold">{s.name}</h2>
      <p className="mb-4 text-soft">
        {s.owner === 'charity'
          ? 'A separate charity. The rules let a bag change owner only once.'
          : s.id === 'main'
            ? 'Collects blood and supplies three storage sites.'
            : 'A storage site. It collects no blood of its own.'}{' '}
        {bags(s.red)} of red cells, {s.platelets} of platelets.{' '}
        <Link to={`/stock?site=${id}`} className="text-pen underline">
          See the shelves
        </Link>
      </p>
      <div className="grid gap-3 sm:grid-cols-2">
        {s.colds.map((c) => (
          <Fridge key={c.id} c={c} />
        ))}
      </div>
    </div>
  )
}

function Fridge({ c }: { c: Cold }) {
  const attempt = useTry()
  const go = (what: string) => attempt(() => call(`/colds/${c.id}/${what}`, {}))
  return (
    <div className="glass p-3.5">
      <p className="text-sm text-[#cfdad5]">{c.name}</p>
      <p className={`font-mono text-2xl ${c.sensorOff ? 'text-[#ffb38a]' : c.temp > c.top ? 'text-[#ff8d7f]' : 'text-digit'}`}>
        {c.sensorOff ? 'NO SIGNAL' : `${c.temp.toFixed(1)} °C`}
      </p>
      <div className="mt-2 flex flex-wrap gap-1.5 text-[13px]">
        {c.fault || c.sensorOff ? (
          <button onClick={() => go('answer')} className="rounded-md bg-digit px-2.5 py-1 font-medium text-ink">
            {c.fault === 'broken' ? 'Repair it' : c.fault ? 'Close the door' : 'Plug it in'}
          </button>
        ) : (
          <>
            <button onClick={() => go('open')} className="rounded-md border border-glass-line px-2.5 py-1 hover:border-digit-dim">
              Leave the door open
            </button>
            <button onClick={() => go('break')} className="rounded-md border border-glass-line px-2.5 py-1 hover:border-digit-dim">
              Break it
            </button>
          </>
        )}
      </div>
    </div>
  )
}

function Counters({ n }: { n: Network }) {
  const t = n.tally
  const list = [
    ['Bags moved in time', t.rescued],
    ['Returned bags back in use', t.backInUse],
    ['Expired', t.redExpired + t.plateletsExpired],
    ['Thrown away with no proof', t.refused],
    ['Requests never met', t.unmet],
  ] as const
  return (
    <section>
      <p className="mb-1.5 text-sm text-soft">
        Since {date(n, n.openedAt)}, {clock(n, n.openedAt)}. Blood lost so far: {rupees(t.lost)}.
      </p>
      <dl className="card grid grid-cols-2 gap-px overflow-hidden bg-line sm:grid-cols-5">
        {list.map(([text, v]) => (
          <div key={text} className="bg-card px-4 py-3">
            <dd className="font-display text-2xl font-semibold">{v}</dd>
            <dt className="text-[13px] text-soft">{text}</dt>
          </div>
        ))}
      </dl>
    </section>
  )
}

function AlarmCard({ n, id }: { n: Network; id: number }) {
  const a = n.alarms.find((x) => x.id === id)!,
    attempt = useTry()
  const cold = [...n.sites.flatMap((s) => s.colds), ...n.trips.map((t) => t.box)].find((c) => c.id === a.cold)
  const chain = ['The driver or technician', 'The medical officer', 'The manager on call']
  return (
    <motion.section
      layout
      initial={{ opacity: 0, x: 20 }}
      animate={{ opacity: 1, x: 0 }}
      role="alert"
      className="rounded-[14px] bg-bad p-4 text-white"
    >
      <h2 className="flex items-center gap-2 text-lg font-semibold">
        <BellRing size={18} className="[animation:pulse-dot_1s_infinite]" />
        {a.text}
      </h2>
      <p className="text-[#ffe1dc]">
        {cold && (cold.fault || cold.sensorOff) ? `For ${span(n.t - a.since)}.` : 'It is cooling down again.'}
      </p>
      <ol className="my-3 space-y-1 text-[15px]">
        {chain.map((c, i) => (
          <li key={c} className={`flex items-center gap-2 ${i > a.level ? 'opacity-45' : ''}`}>
            <span
              className={`grid size-5 place-items-center rounded-full text-[12px] ${i === a.level ? 'bg-white text-bad' : 'border border-white/70'}`}
            >
              {i + 1}
            </span>
            {c} {i === a.level ? 'is being called' : i < a.level ? 'did not answer' : ''}
          </li>
        ))}
      </ol>
      {cold && (cold.fault || cold.sensorOff) && (
        <Button look="plain" onClick={() => attempt(() => call(`/colds/${a.cold}/answer`, {}))}>
          <Wrench size={15} />
          Answer and fix it
        </Button>
      )}
    </motion.section>
  )
}

function HeldCard({ n }: { n: Network }) {
  const attempt = useTry()
  const [sent, setSent] = useState(0)
  const lots = Object.entries(Object.groupBy(n.held, (b) => `${b.site} ${b.held}`)) as [string, typeof n.held][]
  return (
    <motion.section
      layout
      initial={{ opacity: 0, x: 20 }}
      animate={{ opacity: 1, x: 0 }}
      className="rounded-[14px] border-2 border-ink bg-card p-4"
    >
      <h2 className="text-lg font-semibold">
        {n.held.length === 1 ? 'One bag needs a decision' : `${n.held.length} bags need a decision`}
      </h2>
      <p className="mb-3 text-sm text-soft">The box would not open for these. Coldpass never says a bag is safe. A medical officer does.</p>
      <ul className="divide-y divide-line">
        {lots.map(([key, list]) => {
          const b = list[0]
          const decide = async (release: boolean) => {
            setSent(b.id)
            if (!(await attempt(() => call(`/bags/${b.id}/decide`, { release, alike: true })))) setSent(0)
          }
          return (
            <li key={key} className="py-2.5">
              <p className="text-[15px]">
                <b className="font-medium">
                  {bags(list.length)} at {siteName(n, b.site)}.
                </b>{' '}
                {b.held}.
              </p>
              <div className="my-2 flex flex-wrap gap-1.5">
                {list.slice(0, 12).map((x) => (
                  <Link
                    key={x.id}
                    to={`/bags/${x.id}`}
                    aria-label={`Passport for ${x.code}`}
                    title={`${x.code}, ${x.group}`}
                    className="transition-transform hover:scale-125"
                  >
                    <BagIcon kind={x.kind} level={levelOf(x)} held />
                  </Link>
                ))}
              </div>
              <div className="flex gap-2">
                <Button look="plain" disabled={sent === b.id} onClick={() => decide(true)}>
                  Release{list.length > 1 ? ' all' : ''}
                </Button>
                <Button look="ghost" disabled={sent === b.id} onClick={() => decide(false)}>
                  Discard{list.length > 1 ? ' all' : ''}
                </Button>
              </div>
            </li>
          )
        })}
      </ul>
    </motion.section>
  )
}

function Plans({ n }: { n: Network }) {
  const attempt = useTry()
  const urgent = n.plans.filter((p) => p.why === 'urgent')
  return (
    <section>
      <div className="mb-2 flex items-center justify-between">
        <h2 className="text-lg font-semibold">Suggested moves</h2>
        {n.plans.length > 1 && (
          <Button
            look="ghost"
            onClick={() =>
              attempt(async () => {
                const { sent } = await call<{ sent: number }>('/plans/approve-all', { why: 'all' })
                if (sent === 0) throw new Error('Those bags have already been used.')
              }, 'The boxes are on their way.')
            }
          >
            Approve all
          </Button>
        )}
      </div>
      {n.plans.length === 0 && (
        <p className="card p-4 text-soft">
          Nothing to move. The planner looks again every morning at 07:30, and at once when a hospital runs short.
        </p>
      )}
      <ul className="space-y-3">
        <AnimatePresence initial={false}>
          {[...urgent, ...n.plans.filter((p) => p.why !== 'urgent')].map((p, i) => (
            <PlanCard key={p.id} n={n} p={p} first={i === 0} />
          ))}
        </AnimatePresence>
      </ul>
    </section>
  )
}

function PlanCard({ n, p, first }: { n: Network; p: Plan; first: boolean }) {
  const attempt = useTry()
  const [sent, setSent] = useState(false)
  const answer = async (what: string) => {
    setSent(true)
    if (!(await attempt(() => call(`/plans/${p.id}/${what}`, {})))) setSent(false)
  }
  const [open, setOpen] = useState(first) // only the first card starts open, so the list can be read at a glance
  const byGroup = Object.entries(Object.groupBy(p.items, (i) => i.group))
    .map(([g, l]) => `${l!.length} ${g}`)
    .join(', ')
  const title =
    p.why === 'urgent'
      ? `${siteName(n, p.to)} needs ${bags(p.items.length)} now`
      : p.why === 'shortage'
        ? `Fill a shortage at ${siteName(n, p.to)}`
        : `Save ${bags(p.items.length)} from expiring`
  return (
    <motion.li
      layout
      initial={{ opacity: 0, x: 20 }}
      animate={{ opacity: 1, x: 0 }}
      exit={{ opacity: 0, x: 40 }}
      transition={{ duration: 0.2 }}
      className={`card p-4 ${p.why === 'urgent' ? 'border-bad!' : ''}`}
    >
      <h3 className="text-[17px] font-semibold">{title}</h3>
      <p className="mt-0.5 flex items-center gap-1.5 text-sm text-soft">
        {siteName(n, p.from)}
        <ArrowRight size={14} />
        {siteName(n, p.to)}, {p.minutes} min
      </p>
      <p className="text-sm text-soft">
        {p.kind === 'red' ? 'Red cells' : 'Platelets'}: {byGroup}
      </p>
      {p.reason && <p className="mt-2 text-sm">{p.reason}</p>}
      {p.why === 'rescue' && !['main', 'charity'].includes(p.from) && (
        <p className="mt-2 text-sm">
          Allowed only because {p.items.length === 1 ? 'this bag' : 'these bags'} can prove {p.items.length === 1 ? 'it' : 'they'} stayed
          cold. On paper, the main hospital would refuse {p.items.length === 1 ? 'it' : 'them'}.
        </p>
      )}
      {p.why === 'rescue' && (
        <>
          <button onClick={() => setOpen(!open)} aria-expanded={open} className="mt-2 text-sm text-pen underline">
            {open ? 'Hide the reasons' : 'Show the reasons'}
          </button>
          {open && (
            <ul className="mt-2 space-y-2">
              {p.items.slice(0, 6).map((i) => (
                <li key={i.bag} className="grid grid-cols-[92px_minmax(0,1fr)] items-center gap-2 text-[13px]">
                  <span>
                    <Link to={`/bags/${i.bag}`} className="font-mono hover:underline">
                      {i.code}
                    </Link>
                    <br />
                    <span className="text-faint">
                      {i.group}, {daysText(i.daysLeft)}
                    </span>
                  </span>
                  <span>
                    <Chance text="If it stays" v={i.here} />
                    <Chance text="If it moves" v={i.there} good />
                  </span>
                </li>
              ))}
            </ul>
          )}
        </>
      )}
      <div className="mt-3 flex gap-2">
        <Button disabled={sent} onClick={() => answer('approve')}>
          {p.why === 'urgent' ? 'Send it now' : 'Approve'}
        </Button>
        <Button look="ghost" disabled={sent} onClick={() => answer('decline')}>
          Not now
        </Button>
      </div>
    </motion.li>
  )
}

const Chance = ({ text, v, good }: { text: string; v: number; good?: boolean }) => (
  <span className="grid grid-cols-[70px_minmax(0,1fr)_58px] items-center gap-2">
    <span className="text-soft">{text}</span>
    <span className="h-2 overflow-hidden rounded-r bg-ink/8">
      <motion.span
        initial={{ width: 0 }}
        animate={{ width: `${v * 100}%` }}
        transition={{ duration: 0.5 }}
        className={`block h-full rounded-r ${good ? 'bg-ok' : 'bg-[#8b9a92]'}`}
      />
    </span>
    <span className="text-right font-mono">{percent(v)}</span>
  </span>
)

function EmergencyCard({ n }: { n: Network }) {
  const e = n.emergency!,
    failed = !!e.done && e.missed > 0,
    found = e.units - (e.done ? e.missed : e.missing)
  return (
    <motion.section
      layout
      initial={{ opacity: 0, x: 20 }}
      animate={{ opacity: 1, x: 0 }}
      className={`rounded-[14px] p-4 ${failed ? 'bg-bad text-white' : e.done ? 'bg-ok text-white' : 'border-2 border-bad bg-card'}`}
    >
      <h2 className="flex items-center gap-2 text-lg font-semibold">
        <Siren size={18} />
        {failed
          ? `Only ${found} of ${e.units} bags arrived`
          : e.done
            ? `All ${e.units} bags arrived in ${span(e.done - e.at)}`
            : `${siteName(n, e.site)} needs ${bags(e.units)} for ${e.group}`}
      </h2>
      <div className={`my-2 flex gap-1 ${e.done ? '' : 'text-bad'}`}>
        {Array.from({ length: e.units }, (_, i) => (
          <span
            key={i}
            className={`h-3 flex-1 rounded-sm transition-colors ${i < found ? (e.done ? 'bg-white' : 'bg-ok') : 'bg-ink/12'}`}
          />
        ))}
      </div>
      <p className={`text-sm ${failed ? 'text-[#ffe1dc]' : e.done ? 'text-[#d6ece2]' : 'text-soft'}`}>
        {failed
          ? `${bags(e.missed)} never came. The network stops looking after six hours.`
          : e.done
            ? `${e.here} were on the shelf. The rest came from other sites.`
            : `${found} in hand. ${e.missing > 0 ? (n.plans.some((p) => p.why === 'urgent') ? 'Approve the urgent moves below to send the rest.' : e.coming ? 'The rest are on the road.' : 'No other site has a bag that suits.') : ''}`}
      </p>
    </motion.section>
  )
}

function EmergencyDialog({ open, onClose, onSent, n }: { open: boolean; onClose: () => void; onSent: () => void; n: Network }) {
  const [site, setSite] = useState('east'),
    [group, setGroup] = useState('O+'),
    [units, setUnits] = useState(8)
  const attempt = useTry()
  return (
    <Dialog open={open} title="A bus crash. Who has blood?" onClose={onClose}>
      <form
        onSubmit={async (e) => {
          e.preventDefault()
          if (!(await attempt(() => call('/emergency', { site, group, units })))) return
          onClose()
          onSent()
        }}
        className="space-y-4"
      >
        <label className="block text-sm font-medium">
          Where
          <select value={site} onChange={(e) => setSite(e.target.value)} className="field mt-1 font-normal">
            {n.sites.map((s) => (
              <option key={s.id} value={s.id}>
                {s.name}, {bags(s.red)} on the shelf
              </option>
            ))}
          </select>
        </label>
        <fieldset>
          <legend className="text-sm font-medium">Patient's blood group</legend>
          <div className="mt-1 flex flex-wrap gap-1.5">
            {groups.map((g) => (
              <button
                type="button"
                key={g}
                aria-pressed={g === group}
                onClick={() => setGroup(g)}
                className={`min-h-9 min-w-12 rounded-[9px] border px-2 font-mono text-sm ${g === group ? 'border-ink bg-ink text-white' : 'border-[#b4beb9] bg-white hover:border-ink'}`}
              >
                {g}
              </button>
            ))}
          </div>
        </fieldset>
        <label className="block text-sm font-medium">
          Bags needed <span className="font-mono font-normal">{units}</span>
          <input
            type="range"
            min={1}
            max={20}
            value={units}
            onChange={(e) => setUnits(Number(e.target.value))}
            className="mt-1 block w-full accent-[var(--color-pen)]"
          />
        </label>
        <p className="text-sm text-soft">
          The network takes what is on the shelf, then finds the nearest bags that suit and belong there under the rules.
        </p>
        <div className="flex justify-end gap-2">
          <Button type="button" look="ghost" onClick={onClose}>
            Cancel
          </Button>
          <Button look="bad">Find the blood</Button>
        </div>
      </form>
    </Dialog>
  )
}
