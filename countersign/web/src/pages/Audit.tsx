import { keepPreviousData, useQuery } from '@tanstack/react-query'
import { Link2, Search, ShieldAlert } from 'lucide-react'
import { motion } from 'motion/react'
import { useState } from 'react'
import { Link } from 'react-router-dom'
import { type AuditLine, get, send, when } from '../api'
import { Button, Loading, Page, useToast } from '../ui'

export default function Audit() {
  const [q, setQ] = useState('')
  const path = `/audit?q=${encodeURIComponent(q.trim())}`
  // The list on screen stays until the next one is here, so it doesn't blink at each letter.
  const { data: list, error } = useQuery({ queryKey: [path], queryFn: () => get<AuditLine[]>(path), placeholderData: keepPreviousData })
  const [result, setResult] = useState<{ ok: boolean; count: number; brokenAt?: number } | null>(null),
    [busy, setBusy] = useState(false)
  const say = useToast()
  const check = async () => {
    setBusy(true)
    try {
      setResult(await send('POST', '/audit/verify'))
    } catch (e) {
      say((e as Error).message, true)
    } finally {
      setBusy(false)
    }
  }
  return (
    <Page
      title="Audit trail"
      lead="Everything people and the software did, in order. Each line carries a fingerprint of the line before it, so a quiet edit breaks every line after."
      actions={
        <Button onClick={check} busy={busy}>
          <Link2 size={16} />
          Check the chain
        </Button>
      }
    >
      {result && (
        <motion.p
          role="status"
          initial={{ opacity: 0, y: -6 }}
          animate={{ opacity: 1, y: 0 }}
          className={`mb-4 flex items-center gap-2 rounded-xl px-4 py-3 font-medium ${result.ok ? 'bg-ok-bg text-[#0c5941]' : 'bg-bad-bg text-[#8f1d17]'}`}
        >
          {result.ok ? <Link2 size={18} /> : <ShieldAlert size={18} />}
          {result.ok ? `All ${result.count} lines link up.` : `The chain breaks at line ${result.brokenAt}.`}
        </motion.p>
      )}
      <label className="relative mb-4 block w-80 max-w-full">
        <Search size={16} className="absolute top-1/2 left-3 -translate-y-1/2 text-faint" />
        <input
          type="search"
          aria-label="Search the audit trail"
          value={q}
          onChange={(e) => setQ(e.target.value)}
          placeholder="Person, action or test number"
          className="field pl-9! placeholder:text-faint"
        />
      </label>
      {!list ? (
        <Loading error={error} />
      ) : (
        <div className="card overflow-x-auto">
          <table className="w-full text-left text-[15px]">
            <thead className="text-sm text-soft">
              <tr className="border-b border-line">
                {['Line', 'When', 'Who', 'What', 'About', 'Detail', 'Fingerprint'].map((h) => (
                  <th key={h} className="px-4 py-2.5 font-medium">
                    {h}
                  </th>
                ))}
              </tr>
            </thead>
            <tbody>
              {list.map((a) => (
                <tr
                  key={a.seq}
                  className={`border-b border-line align-top last:border-0 ${result && !result.ok && a.seq === result.brokenAt ? 'bg-bad-bg' : ''}`}
                >
                  <td className="px-4 py-2 font-mono text-sm text-faint">{a.seq}</td>
                  <td className="px-4 py-2 whitespace-nowrap text-soft">{when(a.at)}</td>
                  <td className="px-4 py-2 whitespace-nowrap">{a.actor}</td>
                  <td className="px-4 py-2 font-medium whitespace-nowrap">{a.action}</td>
                  <td className="px-4 py-2 font-mono text-sm whitespace-nowrap">
                    {a.subject.startsWith('S-') ? (
                      <Link to={`/samples/${a.subject}`} className="text-pen hover:underline">
                        {a.subject}
                      </Link>
                    ) : (
                      a.subject
                    )}
                  </td>
                  <td className="min-w-72 px-4 py-2 text-soft">{a.detail}</td>
                  <td className="px-4 py-2 font-mono text-[13px] text-faint">{a.hash.slice(0, 8)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </Page>
  )
}
