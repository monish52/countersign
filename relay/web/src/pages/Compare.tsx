import { useQuery } from '@tanstack/react-query'
import { motion } from 'motion/react'
import { useRef, useState } from 'react'
import { type Assume, call, type CompareState, type DayResult, queries } from '../api'
import { Button, Page, useTry } from '../ui'

const rows: { key: keyof DayResult; title: string; show: (v: number) => string; better: 'low' | 'high'; max?: number }[] = [
  { key: 'averageHours', title: 'Average time in the lab', show: (v) => `${v.toFixed(1)} h`, better: 'low' },
  {
    key: 'urgentOnTime',
    title: 'Urgent tubes on time',
    show: (v) => `${v > 0.99 && v < 1 ? (Math.floor(v * 1000) / 10).toFixed(1) : Math.round(v * 100)}%`,
    better: 'high',
    max: 1,
  },
  { key: 'doneBySix', title: 'Finished by 18:00', show: (v) => v.toFixed(0), better: 'high' },
  { key: 'writtenByHand', title: 'Steps written by hand', show: (v) => v.toFixed(0), better: 'low' },
]

export default function Compare() {
  const [a, setA] = useState<Assume>({ tubes: 40, people: 3, writeMinutes: 4, slipPercent: 2, breakdown: true })
  const { data: s } = useQuery({
    queryKey: ['compare'],
    queryFn: () => call<CompareState>('/compare'),
    refetchInterval: (q) => (q.state.data?.busy ? 250 : false),
  })
  const attempt = useTry()
  const start = async () => {
    await attempt(() => call('/compare', a))
    queries.invalidateQueries({ queryKey: ['compare'] })
  }
  const last = useRef(s?.result)
  last.current = s?.result ?? last.current
  const r = last.current // the server forgets the old answer when a new run starts, but the page shouldn't go blank
  const by = (id: string) => r?.labs.find((l) => l.id === id)?.result
  const people = by('people'),
    ahead = by('ahead'),
    urgent = by('urgent')
  return (
    <Page
      title="Is the robot worth it?"
      lead="The same 40 made-up days run through four labs, worked out fresh each time. Change the assumptions and argue with them."
      actions={
        <>
          <Button onClick={start} busy={s?.busy}>
            {r ? 'Run it again' : 'Run 40 days'}
          </Button>
        </>
      }
    >
      <section aria-label="Assumptions" className="card mb-6 grid items-end gap-x-7 gap-y-4 p-5 sm:grid-cols-2 lg:grid-cols-5">
        <Guess
          label="Tubes a day"
          value={a.tubes}
          show={`${a.tubes}`}
          min={10}
          max={80}
          step={5}
          onChange={(tubes) => setA({ ...a, tubes })}
        />
        <Guess
          label="People"
          value={a.people}
          show={`${a.people}`}
          min={1}
          max={8}
          step={1}
          onChange={(people) => setA({ ...a, people })}
        />
        <Guess
          label="Writing up each move"
          value={a.writeMinutes}
          show={`${a.writeMinutes} min`}
          min={0}
          max={15}
          step={1}
          onChange={(writeMinutes) => setA({ ...a, writeMinutes })}
        />
        <Guess
          label="Robot grip slips"
          value={a.slipPercent}
          show={`${a.slipPercent}%`}
          min={0}
          max={20}
          step={1}
          onChange={(slipPercent) => setA({ ...a, slipPercent })}
        />
        <label className="flex items-center gap-2 text-sm font-medium">
          <input
            type="checkbox"
            checked={a.breakdown}
            onChange={(e) => setA({ ...a, breakdown: e.target.checked })}
            className="size-4 accent-[var(--color-pen)]"
          />
          Tester 1 breaks at 11:00
        </label>
      </section>
      {s?.busy && !r && (
        <div className="card p-8" role="status">
          <p className="mb-3 font-medium">Running 160 lab days: {s.percent}%</p>
          <div className="h-2.5 overflow-hidden rounded-full bg-ink/8">
            <div className="h-full rounded-full bg-pen transition-[width] duration-200" style={{ width: `${s.percent}%` }} />
          </div>
        </div>
      )}
      {!s?.busy && s?.problem && (
        <p role="alert" className="mb-5 rounded-xl bg-bad-bg px-4 py-3 text-[#8f1d17]">
          {s.problem}
        </p>
      )}
      {!s?.busy && !r && !s?.problem && (
        <div className="card px-6 py-14 text-center">
          <p className="font-display text-lg font-semibold">Nothing has been run yet</p>
          <p className="text-soft">Press "Run 40 days". It takes a few seconds.</p>
        </div>
      )}
      {!s?.problem && r && people && ahead && urgent && (
        <>
          <p role="status" className="mb-5 max-w-[70ch] min-h-[66px] font-display text-2xl leading-snug font-semibold max-sm:min-h-[132px]">
            {s?.busy ? `Running 160 lab days: ${s.percent}%` : verdict(people, ahead, urgent)}
          </p>
          <div className={`transition-opacity ${s?.busy ? 'opacity-50' : ''} grid gap-5 md:grid-cols-2`}>
            {rows.map((row) => {
              const most = row.max ?? Math.max(...r.labs.map((l) => l.result[row.key]), 0.001)
              const best =
                row.better === 'low' ? Math.min(...r.labs.map((l) => l.result[row.key])) : Math.max(...r.labs.map((l) => l.result[row.key]))
              return (
                <section key={row.key} className="card p-5">
                  <h2 className="mb-3 text-lg font-semibold">{row.title}</h2>
                  <ul className="space-y-3">
                    {r.labs.map((l, i) => {
                      const v = l.result[row.key],
                        win = Math.abs(v - best) < 0.005
                      return (
                        <li key={l.id} className="text-sm">
                          <span className="flex justify-between">
                            <span>{l.name}</span>
                            <span className={`font-mono ${win ? 'font-medium' : 'text-soft'}`}>{row.show(v)}</span>
                          </span>
                          <span className="mt-1 block h-3 rounded-r bg-ink/5">
                            <motion.span
                              initial={false}
                              animate={{ width: `${(v / most) * 100}%` }}
                              transition={{ duration: 0.6, delay: i * 0.06 }}
                              className={`block h-3 rounded-r ${l.id === 'ahead' ? 'bg-pen' : 'bg-[#9fb0c9]'}`}
                            />
                          </span>
                        </li>
                      )
                    })}
                  </ul>
                </section>
              )
            })}
          </div>
          <p className="mt-4 text-sm text-soft">
            This run used {r.assume.tubes} tubes a day, {r.assume.people} {r.assume.people === 1 ? 'person' : 'people'} and{' '}
            {r.assume.writeMinutes} minutes of writing for each move. People work 09:00 to 18:00 with a 45-minute lunch. The robot works all
            night and drops 1 tube in 500. The planner isn't told which tubes are coming or when the broken machine will be back. These are
            guesses, not measurements from a real lab. Tubes still unfinished after 24 hours count as 24 hours from the start of the day,
            which flatters the people's lab.
          </p>
        </>
      )}
      <Payback />
    </Page>
  )
}

function verdict(p: DayResult, a: DayResult, u: DayResult) {
  const gain = Math.round((1 - a.averageHours / u.averageHours) * 100)
  const first =
    a.averageHours < p.averageHours * 0.97
      ? `The robot cuts the average time from ${p.averageHours.toFixed(1)} to ${a.averageHours.toFixed(1)} hours.`
      : 'With these numbers, the people are as quick as the robot.'
  return `${first} ${gain > 0 ? `Planning ahead is ${gain}% quicker than a simple "urgent first" rule.` : 'Looking ahead made no difference this time.'}`
}

const Guess = ({
  label,
  show,
  onChange,
  ...rest
}: {
  label: string
  value: number
  show: string
  min: number
  max: number
  step: number
  onChange: (v: number) => void
}) => (
  <label className="block text-sm font-medium">
    <span className="flex justify-between gap-2">
      {label}
      <span className="font-mono font-normal">{show}</span>
    </span>
    <input type="range" {...rest} onChange={(e) => onChange(Number(e.target.value))} className="mt-1 w-full accent-[var(--color-pen)]" />
  </label>
)

/** The honest part. With real Indian salaries, the robot does not pay for itself on staff alone. */
function Payback() {
  const [price, setPrice] = useState(50),
    [years, setYears] = useState(5),
    [service, setService] = useState(10),
    [pay, setPay] = useState(4.6)
  const yearly = price / years + (price * service) / 100,
    people = yearly / pay
  const bar = (label: string, value: number, show: string, min: number, max: number, step: number, onChange: (v: number) => void) => (
    <Guess {...{ label, value, show, min, max, step, onChange }} />
  )
  return (
    <section className="card mt-8 grid gap-8 p-6 md:grid-cols-2">
      <div className="space-y-4">
        <h2 className="text-xl font-semibold">Does it pay for itself?</h2>
        {bar('Robot bench, installed and approved', price, `₹${price} lakh`, 20, 400, 5, setPrice)}
        {bar('Years of use', years, `${years}`, 3, 10, 1, setYears)}
        {bar('Service each year', service, `${service}% of the price`, 5, 20, 1, setService)}
        {bar('Cost of one analyst each year', pay, `₹${pay.toFixed(1)} lakh`, 2, 15, 0.1, setPay)}
      </div>
      <div className="rounded-xl bg-glass p-6 text-[#e6eeea]">
        <p className="text-digit-dim">It costs</p>
        <p className="digits text-3xl">₹{yearly.toFixed(1)} lakh a year</p>
        <p className="mt-4 text-digit-dim">So it has to free the work of</p>
        <p className="digits text-3xl">{people.toFixed(1)} analysts</p>
        <p className="mt-5 text-[15px]">
          {people > 2
            ? 'Staff savings alone are unlikely to pay for this. Faster release, night work and a cleaner inspection record have to carry the rest.'
            : 'At these numbers, staff savings alone could pay for it.'}
        </p>
        <p className="mt-3 text-sm text-digit-dim">
          The starting values come from my research: an assumed ₹50 lakh for a small bench, and about ₹4.6 lakh a year for an analyst with
          overheads.
        </p>
      </div>
    </section>
  )
}
