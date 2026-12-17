import { useQuery } from '@tanstack/react-query'
import { motion } from 'motion/react'
import { useState } from 'react'
import { call, type CompareState, type Guess, queries, rupees } from '../api'
import { Button, Page, useTry } from '../ui'

const start: Guess = { returnPercent: 1.6, faultsAYear: 0.55, phonePercent: 55 }

export default function Worth() {
  const { data, error } = useQuery({
    queryKey: ['compare'],
    queryFn: () => call<CompareState>('/compare'),
    refetchInterval: (q) => (q.state.data?.busy ? 400 : false),
  })
  const [mine, setG] = useState<Guess | null>(null)
  const g = mine ?? data?.result?.guess ?? start
  const attempt = useTry()
  const run = () =>
    attempt(async () => {
      await call('/compare', g)
      await queries.invalidateQueries({ queryKey: ['compare'] })
    })
  const r = data?.result
  const of = (id: string) => r!.methods.find((m) => m.id === id)!.result
  const most = r ? Math.max(...r.methods.map((m) => m.result.lost)) : 1
  const net = (id: string) => of('paper').lost - of(id).lost - (of(id).trips - of('paper').trips) * r!.tripCost
  const year = r ? (net('both') * 365) / r.days : 0
  return (
    <Page
      title="Is it worth it?"
      lead="Sharing the stock does most of the work, and proof of cold adds a little. That is ordinary software, so we set this idea aside. To find out, we ran the same made-up months four ways. Donations, requests, fridge faults and returned bags are identical. The network isn't told the true demand: its first guess for each site is up to 40% wrong."
    >
      <div className="grid items-start gap-6 xl:grid-cols-[minmax(0,1fr)_350px]">
        <div className="space-y-6">
          <section className="card p-6">
            {data?.problem && !data.busy && (
              <p role="alert" className="mb-4 rounded-xl bg-bad-bg px-4 py-3 text-[#8f1d17]">
                {data.problem}
              </p>
            )}
            {!data ? (
              <p className={`grid min-h-60 place-items-center ${error ? 'text-bad' : 'text-soft'}`}>
                {error ? error.message : 'Loading the comparison'}
              </p>
            ) : !r ? (
              <div className="grid min-h-60 place-items-center text-center">
                <div>
                  <p className="mb-3 max-w-[46ch] text-soft">
                    {data?.busy
                      ? `Playing the months forward. ${data.percent}% done.`
                      : '16 versions of 90 days, four ways of working each. It takes about ten seconds.'}
                  </p>
                  {data?.busy ? <Bar p={data.percent} /> : <Button onClick={run}>Run the comparison</Button>}
                </div>
              </div>
            ) : (
              <>
                <h2 className="text-xl font-semibold">Blood thrown away in {r.days} days</h2>
                <p className="mb-4 text-sm text-soft">
                  Valued at what a centre may charge: ₹{r.redPrice.toLocaleString('en-IN')} for red cells, ₹{r.plateletPrice} for platelets.
                  Average of {r.runs} runs, with the best and worst run beside it.
                </p>
                <ul className="space-y-3.5">
                  {r.methods.map((m) => (
                    <li key={m.id}>
                      <span className="flex justify-between text-[15px]">
                        <span className={m.id === 'both' ? 'font-medium' : ''}>{m.name}</span>
                        <span className="font-mono">
                          {rupees(m.result.lost)}
                          <span className="ml-2 text-[13px] text-faint">
                            {rupees(m.lostRange.low)} to {rupees(m.lostRange.high)}
                          </span>
                        </span>
                      </span>
                      <span className="mt-1 block h-5 rounded-r bg-ink/6">
                        <motion.span
                          initial={false}
                          animate={{ width: `${(m.result.lost / most) * 100}%` }}
                          transition={{ duration: 0.7 }}
                          className={`block h-full rounded-r-[4px] ${m.id === 'both' ? 'bg-pen' : 'bg-[#8f9fce]'}`}
                        />
                      </span>
                    </li>
                  ))}
                </ul>
                {data?.busy && (
                  <div className="mt-4">
                    <Bar p={data.percent} />
                  </div>
                )}
              </>
            )}
          </section>
          {r && (
            <section className="card overflow-x-auto p-6">
              <h2 className="mb-3 text-xl font-semibold">Behind the bars</h2>
              <table className="w-full text-left text-[15px]">
                <thead className="text-sm text-soft">
                  <tr className="border-b border-line">
                    <th className="py-2 font-medium">In {r.days} days</th>
                    {r.methods.map((m) => (
                      <th key={m.id} className="py-2 pl-4 text-right font-medium">
                        {m.name}
                      </th>
                    ))}
                  </tr>
                </thead>
                <tbody>
                  {(
                    [
                      ['Red cells expired', 'redExpired'],
                      ['Platelets expired', 'plateletsExpired'],
                      ['Good returns thrown away', 'refused'],
                      ['Warm bags discarded', 'spoiled'],
                      ['Warm bags used, and nobody knew', 'warmUnnoticed'],
                      ['Requests never met', 'unmet'],
                      ['Trips', 'trips'],
                    ] as const
                  ).map(([t, k]) => (
                    <tr key={k} className="border-b border-line last:border-0">
                      <td className="py-2">{t}</td>
                      {r.methods.map((m) => (
                        <td key={m.id} className="py-2 pl-4 text-right font-mono">
                          {Math.round(m.result[k])}
                        </td>
                      ))}
                    </tr>
                  ))}
                </tbody>
              </table>
            </section>
          )}
        </div>
        <aside className="space-y-6">
          {r && (
            <section className="glass p-6">
              <p className="text-[#cfdad5]">After paying for the extra trips, this network of five sites would keep about</p>
              <p className="digits my-1 font-display text-4xl font-semibold">{rupees(year)}</p>
              <p className="text-[#cfdad5]">a year. That is {rupees(year / 5)} a site, before anyone pays for Coldpass.</p>
            </section>
          )}
          {r && (
            <section className="card p-6">
              <h2 className="mb-2 text-lg font-semibold">Read this honestly</h2>
              <ul className="list-disc space-y-2 pl-5 text-[15px] text-soft">
                <li>
                  Shared stock does most of the work: {rupees(net('stock'))} of the {rupees(net('both'))} saved here. That part is ordinary
                  software.
                </li>
                <li>
                  Proof of cold adds {rupees(net('both') - net('stock'))} on top.{' '}
                  {net('proof') > 20_000
                    ? `On its own it saves ${rupees(net('proof'))}.`
                    : 'On its own it saves almost nothing once trips are paid for.'}
                </li>
                <li>Each bag is counted at its full charge. A centre with blood to spare would really save less.</li>
                <li>An Indian company already sells a locked box with temperature sensors.</li>
                <li>These are made-up months. They show how the pieces fit, not what a real network would save.</li>
              </ul>
            </section>
          )}
          <section className="card p-6">
            <h2 className="mb-3 text-lg font-semibold">Change my guesses</h2>
            <div className="space-y-4">
              <Slide
                text="Bags wards send back"
                show={`${g.returnPercent}%`}
                min={0}
                max={10}
                step={0.2}
                v={g.returnPercent}
                on={(v) => setG({ ...g, returnPercent: v })}
              />
              <Slide
                text="Fridge faults a year, each"
                show={g.faultsAYear.toFixed(1)}
                min={0}
                max={6}
                step={0.1}
                v={g.faultsAYear}
                on={(v) => setG({ ...g, faultsAYear: v })}
              />
              <Slide
                text="Phone calls that find a bag"
                show={`${g.phonePercent}%`}
                min={0}
                max={100}
                step={5}
                v={g.phonePercent}
                on={(v) => setG({ ...g, phonePercent: v })}
              />
              <Button className="w-full" onClick={run} busy={data?.busy}>
                {r ? 'Run it again' : 'Run the comparison'}
              </Button>
            </div>
            <p className="mt-4 text-[13px] text-faint">
              The 1.6% is set so that about 1.5% of issued bags are lost, as one Delhi study found. Trips cost ₹250. Demand, donations and
              faults are my guesses.
            </p>
          </section>
        </aside>
      </div>
    </Page>
  )
}

const Bar = ({ p }: { p: number }) => (
  <div
    role="progressbar"
    aria-valuenow={p}
    aria-valuemin={0}
    aria-valuemax={100}
    className="h-2 w-full min-w-64 overflow-hidden rounded bg-ink/8"
  >
    <div className="h-full bg-pen transition-[width]" style={{ width: `${p}%` }} />
  </div>
)
const Slide = ({
  text,
  show,
  v,
  on,
  ...r
}: {
  text: string
  show: string
  v: number
  on: (v: number) => void
  min: number
  max: number
  step: number
}) => (
  <label className="block text-sm">
    <span className="flex justify-between">
      <span>{text}</span>
      <span className="font-mono">{show}</span>
    </span>
    <input
      type="range"
      {...r}
      value={v}
      onChange={(e) => on(Number(e.target.value))}
      className="mt-1 block w-full accent-[var(--color-pen)]"
    />
  </label>
)
