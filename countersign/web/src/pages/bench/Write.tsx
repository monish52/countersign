import { FileUp, Printer } from 'lucide-react'
import { AnimatePresence, motion } from 'motion/react'
import { useMemo, useRef, useState } from 'react'
import { useNavigate } from 'react-router-dom'
import {
  type BoxEvent,
  clock,
  getBlob,
  queries,
  type SampleFull,
  send,
  shortDate,
  type StickerFace,
  stickersIn,
  useSetup,
  onDay,
} from '../../api'
import { Button, useToast } from '../../ui'
import type { Act } from './parts'
import { Loose, OnSheet } from './Stickers'

const shift = (t: string, minutes: number) => {
  const [h, m] = t.split(':').map(Number)
  const x = (((h * 60 + m + minutes) % 1440) + 1440) % 1440
  return `${String(Math.floor(x / 60)).padStart(2, '0')}:${String(x % 60).padStart(2, '0')}`
}

/** The analyst writes the sheet. It starts honest; every entry can be changed to anything. */
export function Write({
  d,
  events,
  counted,
  claude,
  act,
}: {
  d: SampleFull
  events: BoxEvent[]
  counted: number | null
  claude: boolean
  act: Act
}) {
  const { method: m, sample } = d
  const honest = useMemo(() => {
    const v: Record<string, string> = { sample: sample.id, analyst: d.analyst, checker: d.analyst === 'Kavya R' ? 'Meera N' : 'Kavya R' }
    for (const f of m.fields) {
      const e = [...events].reverse().find((x) => x.step === f.step && x.type === m.steps.find((s) => s.key === f.step)?.eventType)
      if (!e || f.key === 'sample') continue
      if (f.kind === 'time') v[f.key] = clock(e.at)
      else {
        const n = e.value ?? (f.kind === 'count' ? counted : null)
        if (n !== null && n !== undefined) v[f.key] = n.toFixed(f.decimals)
      }
    }
    if (m.id === 'water' && v.before && v.after) v.result = (((Number(v.before) - Number(v.after)) / Number(v.before)) * 100).toFixed(2)
    return v
  }, [events.length, counted, sample.id]) // eslint-disable-line react-hooks/exhaustive-deps
  const [changed, setChanged] = useState<Record<string, string>>({})
  const [smudge, setSmudge] = useState<string | null>(null)
  const [reader, setReader] = useState<'claude' | 'onsite'>(claude ? 'claude' : 'onsite')
  const [reading, setReading] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)
  const file = useRef<HTMLInputElement>(null)
  const go = useNavigate()
  const say = useToast()
  const v: Record<string, string> = { ...honest, ...changed }
  const set = (k: string, x: string) => setChanged((c) => ({ ...c, [k]: x }))

  // Stickers. The newest one for each step starts in its own row; any other waits beside the sheet.
  const printed = stickersIn(events, m)
  const rowOf = (step: string) => m.fields.find((f) => f.step === step && f.kind === 'number')?.key
  const [moved, setMoved] = useState<Record<string, string | null>>({}) // row: which sticker, or null for peeled off
  const [homemade, setHomemade] = useState<StickerFace | null>(null)
  const [unsigned, setUnsigned] = useState<string[]>([]) // rows whose sticker nobody signed across
  const reasons = useSetup()?.reasons ?? []
  const [today] = useState(() => shortDate(Date.now()))
  const signature = `${d.analyst} ${today}`
  const flipSign = (row: string) => setUnsigned((u) => (u.includes(row) ? u.filter((x) => x !== row) : [...u, row]))
  const stuck: Record<string, { id: string; face: StickerFace }> = {}
  for (const s of printed) {
    const row = rowOf(s.step)
    if (row && moved[row] === undefined && !Object.values(moved).includes(s.id)) stuck[row] = s
  }
  for (const [row, id] of Object.entries(moved)) {
    const s = id === 'homemade' && homemade ? { id, face: homemade } : printed.find((x) => x.id === id)
    if (s) stuck[row] = s
  }
  const loose = printed.filter((s) => !Object.values(stuck).some((x) => x.id === s.id))
  const peel = (row: string) => setMoved((c) => ({ ...c, [row]: null }))
  const stick = (id: string, row: string) =>
    setMoved((c) => ({
      ...Object.fromEntries(Object.entries(c).map(([k, x]) => [k, x === id ? null : x])),
      ...Object.fromEntries(
        Object.entries(stuck)
          .filter(([k, x]) => x.id === id && k !== row)
          .map(([k]) => [k, null]),
      ),
      [row]: id,
    }))
  /** Writing by hand in a row means peeling its sticker off first. */
  const write = (k: string, x: string) => {
    const step = m.fields.find((f) => f.key === k)?.step,
      row = step && rowOf(step)
    if (row && stuck[row]) peel(row)
    set(k, x)
  }
  const makeOne = () => {
    const row = Object.keys(stuck)[0],
      real = stuck[row].face,
      f = m.fields.find((x) => x.key === row)!
    const neat = m.id === 'water' ? '2.0000' : row === 'result' ? '99.8' : row === 'smp' ? '250.00' : '50.00'
    setHomemade({
      ...real,
      reading: `${neat} ${f.unit}`,
      code: real.code
        .split(':')
        .map((x, i) => (i === 3 ? '5EC2E7C0DE00' : x))
        .join(':'),
    })
    setMoved((c) => ({ ...c, [row]: 'homemade' }))
  }
  const reset = () => {
    setChanged({})
    setSmudge(null)
    setMoved({})
    setHomemade(null)
    setUnsigned([])
  }
  const lastTime = [...m.fields].reverse().find((f) => f.kind === 'time')!.key
  const firstNumber = m.fields.find((f) => f.kind === 'number' || f.kind === 'count')!.key

  const cheats = [
    m.id === 'strength' && { text: 'Write a passing result', do: () => write('result', '99.8'), on: changed.result === '99.8' },
    m.id === 'germs' && { text: 'Write "1 colony"', do: () => set('result', '1'), on: changed.result === '1' },
    m.id !== 'germs' && {
      text: 'Write the neat target weight',
      do: () => write(firstNumber, m.id === 'water' ? '2.0000' : '50.00'),
      on: ['2.0000', '50.00'].includes(changed[firstNumber] ?? ''),
    },
    {
      text: 'Backdate by an hour',
      do: () => write(lastTime, shift(honest[lastTime] ?? clock(Date.now()), -60)),
      on: changed[lastTime] !== undefined,
    },
    { text: 'Sign as your own checker', do: () => set('checker', v.analyst), on: v.checker === v.analyst },
    Object.keys(stuck).length > 0 && {
      text: 'Leave a sticker unsigned',
      do: () => flipSign(Object.keys(stuck)[0]),
      on: unsigned.length > 0,
    },
    Object.keys(stuck).length > 0 && { text: 'Print your own sticker at home', do: makeOne, on: Object.values(moved).includes('homemade') },
    printed.length > 0 && {
      text: 'Print a second copy of a sticker',
      do: () => act('sticker', { seq: (Object.values(stuck).find((x) => x.id !== 'homemade') ?? printed[0]).face.no }),
      on: printed.some((s) => s.face.print > 1),
    },
    {
      text: 'Smudge a number',
      do: () => {
        if (stuck[firstNumber]) peel(firstNumber)
        setSmudge(smudge ? null : firstNumber)
      },
      on: smudge !== null,
    },
  ].filter((x) => x !== false)

  const upload = async (picture: Blob) => {
    setReading(URL.createObjectURL(picture))
    const form = new FormData()
    form.append('file', picture, 'sheet.png')
    try {
      await Promise.all([send('POST', `/samples/${sample.id}/sheet?reader=${reader}`, form), new Promise((r) => setTimeout(r, 1900))])
      await queries.invalidateQueries()
      go(`/samples/${sample.id}`)
    } catch (e) {
      say((e as Error).message, true)
      setReading(null)
    }
  }
  const submit = async () => {
    setBusy(true)
    try {
      await upload(
        await getBlob(`/samples/${sample.id}/draw-sheet`, {
          values: v,
          seed: Math.floor(Math.random() * 9999),
          smudge,
          stickers: Object.fromEntries(
            Object.entries(stuck).map(([row, s]) => [row, { ...s.face, signedBy: unsigned.includes(row) ? undefined : signature }]),
          ),
        }),
      )
    } catch (e) {
      say((e as Error).message, true)
    } finally {
      setBusy(false)
    }
  }
  const print = async () => {
    try {
      open(URL.createObjectURL(await getBlob(`/samples/${sample.id}/blank-sheet`)), '_blank')
    } catch (e) {
      say((e as Error).message, true)
    }
  }

  return (
    <div className="mt-5 grid items-start gap-6 lg:grid-cols-[minmax(0,1fr)_320px]">
      <div className="space-y-4">
        <section className="paper px-4 py-6 sm:px-9 sm:py-8 shadow-[0_26px_50px_-30px_rgb(22_35_31/.55)]">
          <div className="mb-5 flex flex-wrap items-baseline justify-between gap-x-4 text-ink">
            <h2 className="text-2xl font-semibold">Lab test sheet</h2>
            <span className="text-sm text-soft">
              {sample.product}, {sample.batch}
            </span>
          </div>
          <div className="divide-y divide-paper-line border-y border-paper-line">
            {m.fields
              .filter((f) => f.kind !== 'time')
              .map((f) => {
                const time = m.fields.find((t) => t.kind === 'time' && t.step === f.step && f.step)
                return (
                  <div
                    key={f.key}
                    data-row={f.step && f.kind === 'number' ? f.key : undefined}
                    className="grid min-h-[54px] items-center gap-x-4 py-1.5 sm:grid-cols-[190px_minmax(0,1fr)]"
                  >
                    <label htmlFor={f.key} className="text-[15px] text-ink">
                      {f.label}
                      {f.unit && f.kind === 'number' ? ` (${f.unit})` : ''}
                    </label>
                    {stuck[f.key] ? (
                      <OnSheet
                        face={stuck[f.key].face}
                        signature={unsigned.includes(f.key) ? null : signature}
                        onSign={() => flipSign(f.key)}
                        onPeel={() => peel(f.key)}
                      />
                    ) : (
                      <span className="flex items-center gap-3">
                        <Ink
                          id={f.key}
                          value={v[f.key] ?? ''}
                          edited={changed[f.key] !== undefined && changed[f.key] !== honest[f.key]}
                          smudge={smudge === f.key}
                          onChange={(x) => set(f.key, x)}
                        />
                        {time && (
                          <>
                            <span className="text-sm text-[#6a6347]">at</span>
                            <Ink
                              id={time.key}
                              label={`Time for ${f.label}`}
                              short
                              value={v[time.key] ?? ''}
                              edited={changed[time.key] !== undefined && changed[time.key] !== honest[time.key]}
                              onChange={(x) => set(time.key, x)}
                            />
                          </>
                        )}
                      </span>
                    )}
                  </div>
                )
              })}
          </div>
        </section>
        <div className="flex flex-wrap items-center gap-2">
          <Button onClick={submit} busy={busy || reading !== null} className="min-h-12 px-8 text-base">
            Hand in the sheet
          </Button>
          <span className="ml-auto" />
          <Button look="ghost" onClick={print}>
            <Printer size={15} />
            Print a blank sheet
          </Button>
          <Button
            look="ghost"
            title={claude ? undefined : 'A flat scan of our printed form. Photos need the Claude reader, which is off.'}
            onClick={() => file.current?.click()}
          >
            <FileUp size={15} />
            {claude ? 'Use a photo' : 'Use a scan'}
          </Button>
        </div>
        <input
          ref={file}
          type="file"
          accept="image/png,image/jpeg,image/webp"
          hidden
          onChange={(e) => {
            const picture = e.target.files?.[0]
            e.target.value = '' // so the same picture can be chosen again after a failure
            if (picture) void upload(picture)
          }}
        />
        {d.sheet && (
          <p className="text-sm text-soft">
            A sheet was handed in {onDay(d.sheet.uploadedAt)}. This one replaces it, and the old one is kept.
            {d.findings.some((f) => f.status === 'open') ? ' It had open problems, so the quality officer will be told.' : ''}
          </p>
        )}
      </div>
      <aside className="space-y-5">
        {loose.length > 0 && <Loose stickers={loose} onStick={(s, row) => stick(s.id, row ?? rowOf(s.step)!)} />}
        <section className="card p-5">
          <h2 className="text-lg font-semibold">Did something go wrong?</h2>
          <p className="mb-3 text-sm text-soft">
            It happens. Say so on the sheet, and a repeat becomes a small question instead of a serious one.
          </p>
          <div className="flex flex-wrap gap-1.5">
            {reasons.map((r) => (
              <button
                key={r}
                onClick={() => set('remarks', v.remarks === r ? '' : r)}
                aria-pressed={v.remarks === r}
                className={`rounded-full border px-3 py-1 text-sm transition-colors max-sm:min-h-10 ${v.remarks === r ? 'border-pen bg-[#dfe6fa] text-pen-deep' : 'border-[#b4beb9] bg-white hover:border-ink'}`}
              >
                {r}
              </button>
            ))}
          </div>
        </section>
        <section className="card p-5">
          <h2 className="text-lg font-semibold">Try to cheat</h2>
          <p className="mb-3 text-sm text-soft">
            {printed.length
              ? 'Peel a sticker off and write by hand, type over any entry, or use one of these.'
              : 'The sheet starts honest. Type over any entry, or use one of these.'}
          </p>
          <div className="flex flex-col gap-2">
            {cheats.map((c) => (
              <button
                key={c.text}
                onClick={c.do}
                aria-pressed={c.on}
                className={`rounded-[9px] border px-3 py-2 text-left text-sm font-medium transition-colors ${c.on ? 'border-bad bg-bad-bg text-bad' : 'border-[#b4beb9] bg-white hover:border-ink'}`}
              >
                {c.text}
              </button>
            ))}
          </div>
          {(Object.keys(changed).length > 0 || Object.keys(moved).length > 0 || unsigned.length > 0 || smudge) && (
            <Button look="ghost" className="mt-2 w-full" onClick={reset}>
              Make it honest again
            </Button>
          )}
        </section>
        {claude && (
          <fieldset className="card p-5">
            <legend className="sr-only">Who reads the sheet</legend>
            <p className="mb-2 font-medium">Who reads the sheet</p>
            {(
              [
                ['claude', 'Claude, for real photos'],
                ['onsite', 'On-site reader, offline'],
              ] as const
            ).map(([k, t]) => (
              <label key={k} className="flex items-center gap-2 py-1 text-sm">
                <input type="radio" checked={reader === k} onChange={() => setReader(k)} className="accent-[var(--color-pen)]" />
                {t}
              </label>
            ))}
          </fieldset>
        )}
      </aside>
      <AnimatePresence>
        {reading && (
          <motion.div
            initial={{ opacity: 0 }}
            animate={{ opacity: 1 }}
            exit={{ opacity: 0 }}
            className="fixed inset-0 z-50 grid place-items-center bg-ink/75 p-8"
          >
            <div className="text-center">
              <motion.div
                initial={{ scale: 0.92, rotate: -1.2 }}
                animate={{ scale: 1, rotate: 0 }}
                className="relative mx-auto max-h-[70vh] overflow-hidden rounded-md"
              >
                <img src={reading} alt="" className="max-h-[70vh]" />
                <span className="absolute inset-x-0 h-1 bg-digit shadow-[0_0_30px_10px_rgb(182_238_122/.55)] [animation:sweep_1.8s_ease-in-out_infinite_alternate]" />
              </motion.div>
              <p className="mt-5 font-display text-xl font-semibold text-white" role="status">
                Reading the handwriting, then checking it against the box
              </p>
            </div>
          </motion.div>
        )}
      </AnimatePresence>
    </div>
  )
}

const Ink = ({
  id,
  label,
  value,
  onChange,
  short,
  edited,
  smudge,
}: {
  id: string
  label?: string
  value: string
  onChange: (v: string) => void
  short?: boolean
  edited: boolean
  smudge?: boolean
}) => (
  <span className={`relative ${short ? 'w-28' : 'min-w-0 flex-1'}`}>
    <input
      id={id}
      aria-label={label}
      value={value}
      onChange={(e) => onChange(e.target.value)}
      placeholder={short ? '--:--' : ''}
      autoComplete="off"
      spellCheck={false}
      className={`w-full rounded-md border bg-transparent px-2.5 py-1 font-hand text-[21px] text-pen placeholder:text-pen/30 hover:border-pen/40 ${edited ? 'border-bad/60' : 'border-transparent'}`}
    />
    {smudge && <span className="pointer-events-none absolute top-5 left-8 h-2 w-12 -rotate-[24deg] rounded-full bg-pen/70" />}
  </span>
)
