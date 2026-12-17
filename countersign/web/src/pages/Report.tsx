import { Printer } from 'lucide-react'
import { useState } from 'react'
import { type FindingLine, type Period, useGet, when } from '../api'
import { Button, Loading, Page, SeverityPill } from '../ui'

/** What a head of quality would get after a 30-day check. Prints to PDF from the browser. */
export default function Report() {
  const [days, setDays] = useState(30)
  const [now] = useState(() => Date.now()) // the report is a snapshot, so its time doesn't move while it is open
  const { data: p, error } = useGet<Period>(`/report?days=${days}`)
  const serious = (useGet<FindingLine[]>('/findings').data ?? []).filter(
    (f) => f.severity === 'critical' && f.status !== 'cleared' && f.raisedAt > now - days * 86_400_000,
  )
  if (!p) return <Loading error={error} />
  const share = p.provable ? Math.floor((p.agree / p.provable) * 1000) / 10 : 0
  return (
    <Page
      title="Do your lab sheets agree with your instruments?"
      lead={`Site report for the last ${days} days. Made ${when(now)}. Practice data.`}
      actions={
        <>
          <label className="flex items-center gap-2 text-sm text-soft">
            Period
            <select value={days} onChange={(e) => setDays(Number(e.target.value))} className="field w-auto!">
              {[7, 14, 30].map((d) => (
                <option key={d} value={d}>
                  {d} days
                </option>
              ))}
            </select>
          </label>
          <Button onClick={() => print()}>
            <Printer size={16} />
            Print or save as PDF
          </Button>
        </>
      }
    >
      <section className="card p-7">
        <p className="max-w-[60ch] font-display text-[26px] leading-snug font-semibold">
          {share}% of the entries a device could prove were proved. {p.sheets - p.clean} of {p.sheets} sheets had at least one real problem.
        </p>
        <dl className="mt-6 grid grid-cols-2 gap-x-8 gap-y-5 border-t border-line pt-5 sm:grid-cols-4">
          {[
            ['Sheets checked', p.sheets],
            ['Entries a device could prove', p.provable],
            ['Problems confirmed by a person', p.confirmed],
            ['Cleared with a reason', p.cleared],
          ].map(([t, n]) => (
            <div key={t}>
              <dt className="text-sm text-soft">{t}</dt>
              <dd className="font-display text-3xl font-semibold">{n}</dd>
            </div>
          ))}
        </dl>
      </section>
      <div className="mt-6 grid items-start gap-6 xl:grid-cols-[minmax(0,1fr)_360px]">
        <section className="card p-6">
          <h2 className="mb-3 text-xl font-semibold">What was found</h2>
          <table className="w-full text-left text-[15px]">
            <thead className="text-sm text-soft">
              <tr className="border-b border-line">
                {['Problem', 'Seen on paper alone', 'Confirmed', 'Cleared', 'Open'].map((h, i) => (
                  <th key={h} className={`py-2 font-medium ${i > 1 ? 'text-right' : ''}`}>
                    {h}
                  </th>
                ))}
              </tr>
            </thead>
            <tbody>
              {p.rules.map((r) => (
                <tr key={r.rule} className="border-b border-line last:border-0">
                  <td className="py-2 pr-3">{r.title}</td>
                  <td className="py-2 text-soft">{r.needs === 'paper' ? 'Yes' : 'No'}</td>
                  {[r.confirmed, r.cleared, r.open].map((n, i) => (
                    <td key={i} className={`py-2 text-right font-mono ${n ? '' : 'text-faint'}`}>
                      {n}
                    </td>
                  ))}
                </tr>
              ))}
            </tbody>
          </table>
        </section>
        <section className="card p-6">
          <h2 className="mb-2 text-xl font-semibold">What this can't show</h2>
          <ul className="list-disc space-y-2 pl-5 text-soft">
            <li>The right weight of the wrong powder. A scale knows how heavy something is, not what it is.</li>
            <li>A weighing on a scale that has no box.</li>
            <li>A blank plate scanned in place of the real one.</li>
            <li>Why a mismatch happened. Only people can find that out.</li>
          </ul>
          <h3 className="mt-5 mb-1 text-lg font-semibold">Device records used</h3>
          {p.boxes.map((b) => (
            <p key={b.id} className="flex justify-between text-soft">
              <span>{b.name}</span>
              <span className="font-mono">{b.records}</span>
            </p>
          ))}
        </section>
      </div>
      <section className="card mt-6 p-6">
        <h2 className="mb-3 text-xl font-semibold">Critical problems, one by one</h2>
        <ul className="divide-y divide-line">
          {serious.map((f) => (
            <li key={f.id} className="grid gap-x-6 gap-y-1 py-3 md:grid-cols-[110px_minmax(0,1fr)_minmax(0,1fr)]">
              <span className="font-mono text-sm">
                {f.sampleId}
                <span className="mt-1 block">
                  <SeverityPill severity={f.severity} />
                </span>
              </span>
              <span>
                <b className="font-medium">{f.title}</b>
                <span className="block text-sm text-soft">
                  {f.product}, {f.batch}
                </span>
              </span>
              <span className="text-sm">
                <span className="text-pen">Paper: {f.paper ?? 'nothing'}</span>
                <br />
                Device: {f.device ?? 'nothing'}
              </span>
            </li>
          ))}
          {serious.length === 0 && <li className="py-3 text-soft">None in this period.</li>}
        </ul>
      </section>
    </Page>
  )
}
