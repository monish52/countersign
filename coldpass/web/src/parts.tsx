import { useId, useState } from 'react'
import type { Bag, Kind, Reading } from './api'

export const ink: Record<Kind, string> = { red: '#9c1f33', platelets: '#c98f12' }

/** A bag whose level shows how much of its life is left. */
export function BagIcon({
  kind,
  level,
  size = 28,
  held,
  faint,
}: {
  kind: Kind
  level: number
  size?: number
  held?: boolean
  faint?: boolean
}) {
  const id = useId()
  const top = 6 + (1 - Math.max(0.04, Math.min(1, level))) * 30
  return (
    <svg width={size * 0.72} height={size} viewBox="0 0 32 44" aria-hidden opacity={faint ? 0.45 : 1}>
      <defs>
        <clipPath id={id}>
          <path d="M7 5h18a4 4 0 0 1 4 4v20c0 5-4 8-8 8H11c-4 0-8-3-8-8V9a4 4 0 0 1 4-4Z" />
        </clipPath>
      </defs>
      <g clipPath={`url(#${id})`}>
        <rect width="32" height="44" fill="#fff" />
        <rect x="0" y={top} width="32" height="44" fill={ink[kind]} />
      </g>
      <path
        d="M7 5h18a4 4 0 0 1 4 4v20c0 5-4 8-8 8H11c-4 0-8-3-8-8V9a4 4 0 0 1 4-4Z"
        fill="none"
        stroke={held ? '#16231f' : ink[kind]}
        strokeWidth={held ? 3 : 2}
        strokeDasharray={held ? '4 3' : undefined}
      />
      <path d="M13 37v5M19 37v5M12 5V2h8v3" fill="none" stroke={ink[kind]} strokeWidth="2" strokeLinecap="round" />
    </svg>
  )
}
export const levelOf = (b: Pick<Bag, 'left' | 'life'>) => b.left / b.life

/** Temperature over time, with the limit drawn in. Point at it to read a value; click a point when that is allowed. */
export function TempChart({
  readings,
  top,
  from,
  to,
  label,
  height = 120,
  dark,
  onPick,
}: {
  readings: Reading[]
  top: number
  from: number
  to: number
  label: (t: number) => string
  height?: number
  dark?: boolean
  onPick?: (r: Reading) => void
}) {
  const [at, setAt] = useState<number | null>(null)
  if (readings.length === 0)
    return (
      <p
        className={`grid place-items-center rounded-lg border border-dashed text-sm ${dark ? 'border-glass-line text-digit-dim' : 'border-line text-faint'}`}
        style={{ height }}
      >
        No readings
      </p>
    )
  const W = 600,
    H = height,
    pad = 6
  const all = readings.map((r) => r.value)
  const low = Math.min(...all, top - 6) - 0.5,
    high = Math.max(...all, top) + 1
  const x = (t: number) => pad + ((t - from) / Math.max(1, to - from)) * (W - pad * 2),
    y = (v: number) => H - pad - ((v - low) / (high - low)) * (H - pad * 2)
  const line = readings.map((r, i) => `${i ? 'L' : 'M'}${x(r.at).toFixed(1)} ${y(r.value).toFixed(1)}`).join('')
  const shown = at === null ? null : readings[at]
  const nearest = (e: { clientX: number; currentTarget: Element }) => {
    const b = e.currentTarget.getBoundingClientRect(),
      t = from + ((e.clientX - b.left) / b.width) * (to - from)
    let best = 0
    readings.forEach((r, i) => {
      if (Math.abs(r.at - t) < Math.abs(readings[best].at - t)) best = i
    })
    return best
  }
  const text = dark ? 'text-digit-dim' : 'text-soft'
  return (
    <div>
      <div className="relative" style={{ height }}>
        <svg
          viewBox={`0 0 ${W} ${H}`}
          preserveAspectRatio="none"
          className={`size-full ${onPick ? 'cursor-pointer' : ''}`}
          role="img"
          aria-label={`Temperature, warmest ${Math.max(...all).toFixed(1)} °C, limit ${top} °C`}
          onPointerMove={(e) => setAt(nearest(e))}
          onPointerLeave={() => setAt(null)}
          onClick={(e) => onPick?.(readings[nearest(e)])}
        >
          <rect x="0" y="0" width={W} height={Math.max(0, y(top))} fill="#b3261e" opacity={dark ? 0.22 : 0.08} />
          <path d={`M0 ${y(top)}H${W}`} stroke={dark ? '#ff8d7f' : '#b3261e'} strokeDasharray="5 4" vectorEffect="non-scaling-stroke" />
          {readings.length > 1 && (
            <path
              d={line}
              fill="none"
              stroke={dark ? '#b6ee7a' : '#1f3a9e'}
              strokeWidth="2"
              strokeLinejoin="round"
              vectorEffect="non-scaling-stroke"
            />
          )}
          {shown && <path d={`M${x(shown.at)} 0V${H}`} stroke={dark ? '#93a89f' : '#50605a'} vectorEffect="non-scaling-stroke" />}
        </svg>
        {(readings.length === 1 ? [0] : shown ? [at!] : []).concat(readings.flatMap((r, i) => (r.signed ? [] : [i]))).map((i, k) => (
          <span
            key={k}
            className={`pointer-events-none absolute size-2.5 -translate-x-1/2 -translate-y-1/2 rounded-full border-2 ${dark ? 'border-glass' : 'border-white'} ${readings[i].signed ? (dark ? 'bg-digit' : 'bg-pen') : 'bg-bad'}`}
            style={{ left: `${(x(readings[i].at) / W) * 100}%`, top: y(readings[i].value) }}
          />
        ))}
        <span className={`absolute right-1 text-[12px] ${dark ? 'text-[#ffb4a8]' : 'text-bad'}`} style={{ top: Math.max(0, y(top) - 18) }}>
          limit {top} °C
        </span>
      </div>
      <p className={`mt-1 flex justify-between gap-3 text-[13px] ${text}`}>
        {shown ? (
          <span>
            <b className={`font-mono font-medium ${dark ? 'text-digit' : 'text-ink'}`}>{shown.value.toFixed(1)} °C</b> at {label(shown.at)}
            {!shown.signed && <span className="text-bad"> changed after signing</span>}
            {onPick && <span> Click to tamper with it</span>}
          </span>
        ) : (
          <>
            <span>{label(from)}</span>
            <span>{label(to)}</span>
          </>
        )}
      </p>
    </div>
  )
}
