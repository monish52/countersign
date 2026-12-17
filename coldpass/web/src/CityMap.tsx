import { LockKeyhole, Siren, ThermometerSnowflake, Unplug } from 'lucide-react'
import { motion } from 'motion/react'
import { useEffect, useRef } from 'react'
import { type Network, type Site, type Trip, timeNow } from './api'

const W = 1000,
  H = 700
type P = { x: number; y: number }
const at = (s: Site): P => ({ x: s.x * 10, y: s.y * 7.6 + 40 })

/** Each pair of sites shares one curved road, bent the same way from both ends. */
function road(a: Site, b: Site): [P, P, P] {
  const [p, q] = [at(a), at(b)]
  const flip = a.id < b.id ? 1 : -1
  return [p, { x: (p.x + q.x) / 2 + (q.y - p.y) * 0.14 * flip, y: (p.y + q.y) / 2 - (q.x - p.x) * 0.14 * flip }, q]
}
const path = ([a, c, b]: [P, P, P]) => `M${a.x} ${a.y}Q${c.x} ${c.y} ${b.x} ${b.y}`
const along = ([a, c, b]: [P, P, P], k: number): P => ({
  x: (1 - k) ** 2 * a.x + 2 * (1 - k) * k * c.x + k * k * b.x,
  y: (1 - k) ** 2 * a.y + 2 * (1 - k) * k * c.y + k * k * b.y,
})

export default function CityMap({ network: n, picked, onPick }: { network: Network; picked: string | null; onPick: (id: string) => void }) {
  const site = (id: string) => n.sites.find((s) => s.id === id)!
  const pairs = n.sites.flatMap((a, i) => n.sites.slice(i + 1).map((b) => [a, b] as const))
  const busy = new Set(n.trips.map((t) => [t.from, t.to].sort().join()))
  return (
    <div
      className="relative overflow-hidden rounded-[14px] border border-line max-sm:aspect-square!"
      style={{ aspectRatio: `${W} / ${H}` }}
    >
      <svg viewBox={`0 0 ${W} ${H}`} preserveAspectRatio="none" className="absolute inset-0 size-full" aria-hidden>
        <rect width={W} height={H} fill="#e4eae4" />
        <path d="M0 0H150C118 70 176 128 132 210C96 280 150 340 104 420C74 480 118 540 70 610C56 640 74 680 60 700H0Z" fill="#c7d9e0" />
        <path d="M0 0H126C96 74 152 130 108 212C74 282 126 342 80 422C52 482 94 540 48 612C36 640 52 680 40 700H0Z" fill="#b9cfd8" />
        {[
          [560, 60, 150, 90],
          [300, 560, 190, 80],
          [880, 400, 90, 120],
          [610, 560, 110, 70],
          [250, 250, 90, 110],
        ].map(([x, y, w, h], i) => (
          <rect key={i} x={x} y={y} width={w} height={h} rx="26" fill="#d3e0d0" />
        ))}
        <path
          d="M190 0C230 150 180 300 240 420S220 640 260 700M0 330C240 300 420 380 620 330S880 250 1000 290M520 0C500 160 560 300 540 460S600 620 590 700"
          fill="none"
          stroke="#f3f6f3"
          strokeWidth="7"
        />
        {pairs.map(([a, b]) => (
          <path key={a.id + b.id} d={path(road(a, b))} fill="none" stroke="#fff" strokeWidth="11" strokeLinecap="round" />
        ))}
        {pairs.map(([a, b]) => {
          const on = busy.has([a.id, b.id].sort().join())
          return (
            <path
              key={a.id + b.id}
              d={path(road(a, b))}
              fill="none"
              stroke={on ? '#16231f' : '#b9c6bf'}
              strokeWidth={on ? 3 : 1.5}
              strokeDasharray={on ? undefined : '2 7'}
              strokeLinecap="round"
            />
          )
        })}
      </svg>
      {n.sites.map((s) => (
        <SiteMark
          key={s.id}
          site={s}
          on={picked === s.id}
          emergency={n.emergency?.site === s.id && !n.emergency.done}
          onClick={() => onPick(s.id)}
        />
      ))}
      {n.trips.map((t) => (
        <BoxMark
          key={t.id}
          trip={t}
          network={n}
          road={road(site(t.from), site(t.to))}
          on={picked === t.box.id}
          onClick={() => onPick(t.box.id)}
        />
      ))}
    </div>
  )
}

function SiteMark({ site: s, on, emergency, onClick }: { site: Site; on: boolean; emergency: boolean; onClick: () => void }) {
  const p = at(s)
  const trouble = s.colds.some((c) => c.temp > c.top || c.sensorOff)
  return (
    <button
      onClick={onClick}
      aria-pressed={on}
      style={{ left: `${(p.x / W) * 100}%`, top: `${(p.y / H) * 100}%` }}
      className={`absolute -translate-x-1/2 -translate-y-1/2 rounded-xl border-2 bg-white px-3 py-2 text-left max-sm:px-2 shadow-[0_10px_24px_-12px_rgb(22_35_31/.55)] transition-[border-color,scale] hover:scale-[1.04] ${on ? 'border-pen' : trouble || emergency ? 'border-bad' : s.owner === 'charity' ? 'border-[#8f7bb5]' : 'border-ink'}`}
    >
      {emergency && (
        <motion.span
          animate={{ scale: [1, 1.9], opacity: [0.55, 0] }}
          transition={{ duration: 1.4, repeat: Infinity }}
          className="absolute inset-0 rounded-xl bg-bad"
        />
      )}
      <span className="relative flex items-center gap-1.5 text-[13px] leading-tight font-medium whitespace-nowrap">
        {emergency && <Siren size={14} className="text-bad" />}
        {s.name}
      </span>
      <span className="relative mt-0.5 flex items-center gap-2.5 font-mono text-[13px]">
        <span className="flex items-center gap-1">
          <span className="size-2 rounded-full bg-[#9c1f33]" />
          {s.red}
        </span>
        <span className="flex items-center gap-1">
          <span className="size-2 rounded-full bg-[#c98f12]" />
          {s.platelets}
        </span>
        {s.old > 0 && <span className="rounded bg-warn-bg px-1 text-[12px] whitespace-nowrap text-warn max-sm:hidden">{s.old} old</span>}
        {s.held > 0 && <span className="rounded bg-ink px-1 text-[12px] whitespace-nowrap text-white">{s.held} held</span>}
      </span>
    </button>
  )
}

/** Moves by itself between server messages. React only redraws it when something about the trip changes. */
function BoxMark({
  trip: t,
  network: n,
  road: r,
  on,
  onClick,
}: {
  trip: Trip
  network: Network
  road: [P, P, P]
  on: boolean
  onClick: () => void
}) {
  const ref = useRef<HTMLButtonElement>(null)
  const live = useRef({ n, t, r })
  live.current = { n, t, r }
  useEffect(() => {
    let frame = 0
    const go = () => {
      const { n, t, r } = live.current
      const k = Math.max(0, Math.min(1, (timeNow(n) - t.leaves) / (t.arrives - t.leaves)))
      const p = along(r, k)
      if (ref.current) {
        ref.current.style.left = `${(p.x / W) * 100}%`
        ref.current.style.top = `${(p.y / H) * 100}%`
      }
      frame = requestAnimationFrame(go)
    }
    go()
    return () => cancelAnimationFrame(frame)
  }, [])
  const hot = t.box.temp > t.box.top
  return (
    <button
      ref={ref}
      onClick={onClick}
      aria-pressed={on}
      className={`absolute z-10 flex -translate-x-1/2 -translate-y-1/2 items-center gap-1.5 rounded-lg border-2 px-2 py-1 font-mono text-[13px] whitespace-nowrap shadow-lg ${hot ? 'border-bad bg-bad text-white' : t.box.sensorOff ? 'border-[#ffb38a] bg-glass text-[#ffb38a]' : `bg-glass text-digit ${on ? 'border-white' : 'border-glass'}`}`}
    >
      {t.box.sensorOff ? <Unplug size={13} /> : t.box.fault ? <LockKeyhole size={13} /> : <ThermometerSnowflake size={13} />}
      {t.box.sensorOff ? '--.-' : t.box.temp.toFixed(1)}°
      <span className={`text-[12px] ${hot ? 'text-white' : 'text-digit-dim'}`}>×{t.bags}</span>
    </button>
  )
}
