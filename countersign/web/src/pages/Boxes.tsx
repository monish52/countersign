import { Hammer, Power, ShieldAlert, ShieldCheck } from 'lucide-react'
import { motion } from 'motion/react'
import { useState } from 'react'
import { Link } from 'react-router-dom'
import { type BenchBox, type BoxEvent, clockSec, num, queries, send, useGet, useMe, usePeople, when } from '../api'
import { Button, Dialog, Loading, Page, useToast } from '../ui'

type Result = { count: number; problems: { kind: string; seq: number; sampleId?: string; detail: string }[] }

export default function Boxes() {
  const { data: boxes, error } = useGet<BenchBox[]>('/boxes')
  const admin = useMe()?.role === 'admin'
  const [adding, setAdding] = useState(false)
  if (!boxes) return <Loading error={error} />
  return (
    <Page
      title="Bench boxes"
      lead="Each box holds a secret key that never leaves it, and signs everything it sees. Countersign keeps only the public half, which can check a signature but not make one."
      actions={admin ? <Button onClick={() => setAdding(true)}>Add a box</Button> : undefined}
    >
      <div className="grid items-start gap-6 xl:grid-cols-2">
        {boxes.map((b) => (
          <BoxCard key={b.id} box={b} admin={admin} />
        ))}
      </div>
      <AddBox open={adding} onClose={() => setAdding(false)} />
    </Page>
  )
}

function BoxCard({ box: b, admin }: { box: BenchBox; admin: boolean }) {
  const [result, setResult] = useState<Result | null>(null),
    [busy, setBusy] = useState(false),
    [target, setTarget] = useState<BoxEvent | null>(null)
  const say = useToast()
  const check = async () => {
    setBusy(true)
    setResult(null)
    try {
      const [r] = await Promise.all([send<Result>('POST', `/boxes/${b.id}/verify`), new Promise((x) => setTimeout(x, 700))])
      setResult(r)
      queries.invalidateQueries()
    } catch (e) {
      say((e as Error).message, true)
    } finally {
      setBusy(false)
    }
  }
  const flip = async () => {
    try {
      await send('POST', `/boxes/${b.id}/switch`, { on: b.status !== 'active' })
      say(b.status === 'active' ? `${b.name} is off. Its records are refused.` : `${b.name} is on again.`)
    } catch (e) {
      say((e as Error).message, true)
    }
  }
  const practice = usePeople()?.practice
  const good = result?.problems.length === 0
  return (
    <section className="card overflow-hidden">
      <div className="flex items-start justify-between gap-4 p-5">
        <div>
          <h2 className="text-xl font-semibold">{b.name}</h2>
          <p className="text-soft">
            {b.place}.{' '}
            {b.status === 'invited' ? 'Waiting to join.' : b.lastSeen ? `Last heard from ${when(b.lastSeen)}.` : 'Not heard from yet.'}
          </p>
        </div>
        <span
          className={`rounded-full px-3 py-0.5 text-sm font-medium ${b.status === 'active' ? 'bg-ok-bg text-ok' : b.status === 'off' ? 'bg-bad-bg text-bad' : 'bg-warn-bg text-warn'}`}
        >
          {{ active: 'On', off: 'Switched off', invited: 'Invited' }[b.status]}
        </span>
      </div>
      {b.status === 'invited' ? (
        <div className="border-t border-line p-5">
          <p>Start the new box with this one-time code. It makes its own key, and the code stops working.</p>
          <code className="mt-3 block overflow-x-auto rounded-lg bg-glass px-4 py-3 font-mono text-[13px] text-digit">
            dotnet run --project src/Countersign.Box -- --BoxId {b.id} --JoinCode {b.enrolCode} --Urls http://localhost:5202
          </code>
        </div>
      ) : (
        <>
          <div className="bg-glass px-5 py-4">
            <div className="mb-2 flex justify-between text-sm text-digit-dim">
              <span>Newest records</span>
              <span>
                Key <span className="font-mono">{b.fingerprint}</span>
              </span>
            </div>
            <ul>
              {b.recent.map((e, i) => (
                <motion.li
                  key={e.seq}
                  layout
                  initial={{ opacity: 0 }}
                  animate={{ opacity: 1 }}
                  transition={{ delay: i * 0.03 }}
                  className="group grid grid-cols-[52px_76px_minmax(0,1fr)_auto] items-center gap-2 border-t border-glass-line py-1.5 text-sm"
                >
                  <span className="digits">#{e.seq}</span>
                  <span className="font-mono text-[13px] text-digit-dim">{clockSec(e.at)}</span>
                  <span className="truncate text-[#dbe5e0]">
                    {
                      {
                        scan: 'Scanned',
                        weight: 'Weighed',
                        weight_unsaved: 'Not saved',
                        photo: 'Photo',
                        run: 'Machine run',
                        label: `Sticker for #${e.value}, ${e.unit}`,
                      }[e.type]
                    }{' '}
                    {e.type !== 'label' && e.value !== undefined && e.value !== null && (
                      <span className="digits">
                        {num(e.value, e.unit === 'g' ? 4 : e.unit === 'mg' ? 2 : e.unit === '%' ? 1 : 0)} {e.unit}
                      </span>
                    )}{' '}
                    {e.sampleId && (
                      <Link to={`/samples/${e.sampleId}`} className="text-digit-dim underline-offset-2 hover:underline">
                        {e.sampleId}
                      </Link>
                    )}
                  </span>
                  {practice && e.value !== undefined && e.value !== null && e.type !== 'photo' && e.type !== 'label' ? (
                    <button
                      data-guide="tamper"
                      onClick={() => setTarget(e)}
                      className="flex items-center gap-1.5 rounded-md px-2 py-0.5 text-[13px] text-[#ffb4a8] hover:bg-glass-2"
                    >
                      <Hammer size={13} />
                      Tamper
                    </button>
                  ) : (
                    <span />
                  )}
                </motion.li>
              ))}
            </ul>
          </div>
          <div className="p-5">
            <div className="flex flex-wrap gap-2">
              <Button onClick={check} busy={busy}>
                <ShieldCheck size={16} />
                Check every signature
              </Button>
              {admin && (
                <Button look="plain" onClick={flip}>
                  <Power size={15} />
                  {b.status === 'active' ? 'Switch off' : 'Switch on'}
                </Button>
              )}
            </div>
            {result && (
              <motion.div
                role="status"
                initial={{ opacity: 0, y: 8 }}
                animate={{ opacity: 1, y: 0 }}
                className={`mt-4 rounded-xl px-4 py-3 ${good ? 'bg-ok-bg text-[#0c5941]' : 'bg-bad-bg text-[#8f1d17]'}`}
              >
                <p className="flex items-center gap-2 font-medium">
                  {good ? <ShieldCheck size={18} /> : <ShieldAlert size={18} />}
                  {good
                    ? `All ${result.count} records are exactly as the box signed them.`
                    : `Someone changed this log after it was signed.`}
                </p>
                {!good && (
                  <ul className="mt-2 space-y-1 text-[15px]">
                    {result.problems.map((p, i) => (
                      <li key={i}>
                        {p.detail}{' '}
                        {p.sampleId && (
                          <Link className="underline" to={`/samples/${p.sampleId}`}>
                            {p.sampleId}
                          </Link>
                        )}
                      </li>
                    ))}
                  </ul>
                )}
              </motion.div>
            )}
          </div>
        </>
      )}
      <Tamper
        event={target}
        onClose={() => setTarget(null)}
        onDone={() => {
          setResult(null)
          setTarget(null)
          say('The database was changed. Now check the signatures.')
        }}
      />
    </section>
  )
}

/** Practice only: does what someone with the database password could do. */
function Tamper({ event, onClose, onDone }: { event: BoxEvent | null; onClose: () => void; onDone: () => void }) {
  const [value, setValue] = useState('')
  const say = useToast()
  const go = async (remove: boolean) => {
    try {
      await send('POST', '/practice/edit-record', { boxId: event!.boxId, seq: event!.seq, value: Number(value) || 0, delete: remove })
      await queries.invalidateQueries()
      onDone()
      setValue('')
    } catch (e) {
      say((e as Error).message, true)
    }
  }
  return (
    <Dialog open={event !== null} title={`Change record ${event?.seq ?? ''} in the database`} onClose={onClose}>
      <p className="text-soft">
        This skips the app and edits the stored data, the way someone with the database password could. The box signed{' '}
        <span className="font-mono text-ink">
          {event?.value} {event?.unit}
        </span>
        .
      </p>
      <label className="mt-4 block text-sm font-medium">
        Make it say
        <input
          value={value}
          onChange={(e) => setValue(e.target.value)}
          placeholder={String(event?.value ?? '')}
          inputMode="decimal"
          className="field mt-1 font-mono"
          autoFocus
        />
      </label>
      <div className="mt-5 flex justify-end gap-2">
        <Button look="plain" onClick={() => go(true)}>
          Delete the record
        </Button>
        <Button look="bad" disabled={!value.trim() || Number.isNaN(Number(value))} onClick={() => go(false)}>
          Change it
        </Button>
      </div>
    </Dialog>
  )
}

function AddBox({ open, onClose }: { open: boolean; onClose: () => void }) {
  const [name, setName] = useState('Bench 3'),
    [place, setPlace] = useState('Chemistry lab')
  const say = useToast()
  const add = async (e: { preventDefault: () => void }) => {
    e.preventDefault()
    try {
      await send('POST', '/boxes', { name, place })
      await queries.invalidateQueries()
      onClose()
    } catch (x) {
      say((x as Error).message, true)
    }
  }
  return (
    <Dialog open={open} title="Add a box" onClose={onClose}>
      <form onSubmit={add} className="space-y-4">
        <label className="block text-sm font-medium">
          Name
          <input value={name} onChange={(e) => setName(e.target.value)} className="field mt-1 font-normal" />
        </label>
        <label className="block text-sm font-medium">
          Where it sits
          <input value={place} onChange={(e) => setPlace(e.target.value)} className="field mt-1 font-normal" />
        </label>
        <div className="flex justify-end">
          <Button>Make a joining code</Button>
        </div>
      </form>
    </Dialog>
  )
}
