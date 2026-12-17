import { useQuery } from '@tanstack/react-query'
import { Hammer, Search, ShieldAlert, ShieldCheck } from 'lucide-react'
import { motion } from 'motion/react'
import { useState } from 'react'
import { call, type LabRecord, queries, useLab } from '../api'
import { Button, Dialog, Page, useTry } from '../ui'

type Result = { count: number; problems: { seq: number; detail: string }[] }
const words: Record<string, string> = {
  scan: 'Label scanned',
  weight: 'Weighed',
  run: 'Tested',
  broke: 'Machine broke',
  repaired: 'Repaired',
  dropped: 'Tube dropped',
  decision: 'Person decided',
  prep: 'Prepared',
  warm: 'Kept warm',
}

export default function Records() {
  const [q, setQ] = useState(''),
    [result, setResult] = useState<Result | null>(null),
    [busy, setBusy] = useState(false),
    [target, setTarget] = useState<LabRecord | null>(null),
    [value, setValue] = useState('')
  const now = useLab().records,
    [held, setHeld] = useState<number | null>(null),
    live = held ?? now // the list waits while a mouse is on it, so a row never moves away from a click
  const { data, error } = useQuery({
    queryKey: ['records', q, live],
    queryFn: () => call<LabRecord[]>(`/records?q=${encodeURIComponent(q)}`),
    placeholderData: (x) => x,
  })
  const list = data ?? []
  const attempt = useTry()
  const check = async () => {
    setBusy(true)
    await attempt(async () => setResult(await call<Result>('/records/verify', {})))
    setBusy(false)
  }
  const good = result?.problems.length === 0
  const bad = new Set(result?.problems.map((p) => p.seq))
  const tamper = async (e: { preventDefault: () => void }) => {
    e.preventDefault()
    if (
      await attempt(
        () => call(`/records/${target!.seq}/tamper`, { value: Number(value) }),
        'The database was changed. Now check the signatures.',
      )
    ) {
      setTarget(null)
      setValue('')
      setResult(null)
      queries.invalidateQueries({ queryKey: ['records'] })
    }
  }
  return (
    <Page
      title="Signed records"
      lead="Every machine writes its own record the moment it finishes. Nobody types anything. The signatures are the same ones Countersign uses, so both products can share one history."
      actions={
        <Button onClick={check} busy={busy}>
          <ShieldCheck size={16} />
          Check every signature
        </Button>
      }
    >
      {result && (
        <motion.div
          role="status"
          initial={{ opacity: 0, y: -6 }}
          animate={{ opacity: 1, y: 0 }}
          className={`mb-4 rounded-xl px-4 py-3 ${good ? 'bg-ok-bg text-[#0c5941]' : 'bg-bad-bg text-[#8f1d17]'}`}
        >
          <p className="flex items-center gap-2 font-medium">
            {good ? <ShieldCheck size={18} /> : <ShieldAlert size={18} />}
            {good
              ? `All ${result.count} records are exactly as the machines signed them.`
              : 'Someone changed this history after it was signed.'}
          </p>
          {!good && (
            <ul className="mt-1 text-sm">
              {result.problems.slice(0, 5).map((p, i) => (
                <li key={i}>{p.detail}</li>
              ))}
            </ul>
          )}
        </motion.div>
      )}
      <label className="relative mb-4 block w-72">
        <Search size={16} className="absolute top-1/2 left-3 -translate-y-1/2 text-faint" />
        <input
          type="search"
          aria-label="Find a tube"
          placeholder="Tube, such as T-4002"
          value={q}
          onChange={(e) => setQ(e.target.value)}
          className="field pl-9! placeholder:text-faint"
        />
      </label>
      <div className="card overflow-x-auto" onMouseEnter={() => setHeld(now)} onMouseLeave={() => setHeld(null)}>
        <table className="w-full text-left text-[15px]">
          <thead className="text-sm text-soft">
            <tr className="border-b border-line">
              {['Record', 'Lab time', 'Tube', 'What', 'Reading', 'Fingerprint', ''].map((h) => (
                <th key={h} className="px-4 py-2.5 font-medium">
                  {h}
                </th>
              ))}
            </tr>
          </thead>
          <tbody>
            {list.map((r) => (
              <tr key={r.seq} className={`border-b border-line last:border-0 ${bad.has(r.seq) ? 'bg-bad-bg' : ''}`}>
                <td className="px-4 py-2 font-mono text-sm text-faint">{r.seq}</td>
                <td className="px-4 py-2 font-mono text-sm">{new Date(r.at).toLocaleTimeString('en-GB')}</td>
                <td className="px-4 py-2 font-mono text-sm">{r.sampleId}</td>
                <td className="px-4 py-2">
                  {words[r.type] ?? r.type}
                  {['decision', 'dropped'].includes(r.type) && r.step && <span className="block text-sm text-soft">{r.step}</span>}
                </td>
                <td className="px-4 py-2 font-mono">{r.value !== undefined && r.value !== null ? `${r.value} ${r.unit}` : ''}</td>
                <td className="px-4 py-2 font-mono text-[13px] text-faint">{r.hash.slice(0, 10)}</td>
                <td className="px-4 py-1 text-right">
                  {r.value !== undefined && r.value !== null && (
                    <button
                      onClick={() => {
                        setTarget(r)
                        setValue('')
                      }}
                      className="inline-flex items-center gap-1.5 rounded-md px-2 py-1 text-[13px] text-bad max-sm:min-h-10 hover:bg-bad-bg"
                    >
                      <Hammer size={13} />
                      Tamper
                    </button>
                  )}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
        {list.length === 0 && (
          <p role={error ? 'alert' : undefined} className={`p-8 text-center ${error ? 'text-bad' : 'text-soft'}`}>
            {error ? error.message : !data ? 'Loading the records' : q ? 'No record matches that.' : 'No records yet.'}
          </p>
        )}
      </div>
      {list.length === 300 && <p className="mt-3 text-sm text-soft">These are the newest 300. Search for a tube to see older ones.</p>}
      <Dialog open={target !== null} title={`Change record ${target?.seq ?? ''} in the database`} onClose={() => setTarget(null)}>
        <p className="text-soft">
          This edits the stored data directly, as someone with the database password could. The machine signed{' '}
          <span className="font-mono text-ink">
            {target?.value} {target?.unit}
          </span>
          .
        </p>
        <form onSubmit={tamper}>
          <label className="mt-4 block text-sm font-medium">
            Make it say
            <input
              value={value}
              onChange={(e) => setValue(e.target.value)}
              inputMode="decimal"
              className="field mt-1 font-mono"
              autoFocus
            />
          </label>
          <div className="mt-5 flex justify-end">
            <Button look="bad" disabled={!value.trim() || Number.isNaN(Number(value))}>
              Change it
            </Button>
          </div>
        </form>
      </Dialog>
    </Page>
  )
}
