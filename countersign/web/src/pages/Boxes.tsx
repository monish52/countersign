import { Hammer, Power, ShieldAlert, ShieldCheck } from 'lucide-react'
import { motion } from 'motion/react'
import { useState } from 'react'
import { Link } from 'react-router-dom'
import { type BenchBox, type BoxEvent, type MachineLine, num, queries, send, useGet, useMe, usePeople, when, onDay } from '../api'
import { Button, Dialog, Loading, Page, useToast } from '../ui'

type Result = { count: number; problems: { kind: string; seq: number; sampleId?: string; detail: string }[] }

export default function Boxes() {
  const { data: boxes, error } = useGet<BenchBox[]>('/boxes')
  const admin = useMe()?.role === 'admin'
  const [adding, setAdding] = useState(false)
  if (!boxes) return <Loading error={error} />
  return (
    <Page
      title="Machines"
      lead="Every machine the box can read, and the last thing it said. The box signs each reading with a key that never leaves it."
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

/** How many decimals each kind of reading is shown with. */
const places: Record<string, number> = { g: 4, mg: 2, pH: 2, 'uS/cm': 2, '%': 1, Pa: 1 }

const wayIn = { port: 'Through its port', file: 'From its files', camera: 'By camera' }

function MachineTable({ machines }: { machines: MachineLine[] }) {
  if (!machines.length)
    return <p className="border-t border-line px-5 py-4 text-soft">No machine has sent a reading through this box yet.</p>
  return (
    <ul className="divide-y divide-line border-t border-line">
      {machines.map((m) => (
        <li
          key={m.id}
          className="grid grid-cols-[minmax(0,1fr)_132px] items-center gap-x-4 gap-y-1 px-5 py-3 sm:grid-cols-[minmax(0,1fr)_132px_132px]"
        >
          <span>
            <span className="block font-medium">{m.name}</span>
            <span className="text-sm text-soft">{m.what}</span>
          </span>
          <span className="text-sm text-soft max-sm:order-last">{wayIn[m.wayIn]}</span>
          <span className="text-right text-sm">
            {m.lastValue !== undefined && m.lastValue !== null && (
              <span className="block font-mono">
                {Number(m.lastValue.toFixed(4))} {m.lastUnit}
              </span>
            )}
            <span className={m.quiet ? 'font-medium text-bad' : 'text-soft'}>
              {m.quiet ? 'Quiet since ' : ''}
              {when(m.lastAt)}
            </span>
          </span>
        </li>
      ))}
    </ul>
  )
}

function BoxCard({ box: b, admin }: { box: BenchBox; admin: boolean }) {
  const [result, setResult] = useState<Result | null>(null),
    [busy, setBusy] = useState(false),
    [target, setTarget] = useState<BoxEvent | null>(null)
  const say = useToast()
  const check = async () => {
    setBusy(true)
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
  const broken = new Set(result?.problems.map((p) => p.seq)) // once checked, a changed number stops looking like a real one
  return (
    <section className="card overflow-hidden">
      <div className="flex items-start justify-between gap-4 p-5">
        <div>
          <h2 className="text-xl font-semibold">{b.name}</h2>
          <p className="text-soft">
            {b.place}.{' '}
            {b.status === 'invited' ? 'Waiting to join.' : b.lastSeen ? `Last heard from ${onDay(b.lastSeen)}.` : 'Not heard from yet.'}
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
          <MachineTable machines={b.machines} />
          <div className="bg-glass px-5 py-4">
            <div className="mb-2 flex flex-wrap justify-between gap-x-4 text-sm text-digit-dim">
              <span>Newest test readings. Missing numbers are the incubator's.</span>
              <span className="whitespace-nowrap">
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
                  className="group grid grid-cols-[44px_100px_minmax(0,1fr)_auto] max-sm:grid-cols-[44px_minmax(0,1fr)_auto] items-center gap-2 border-t border-glass-line py-1.5 text-sm"
                >
                  <span className={broken.has(e.seq) ? 'font-mono text-[#ffb4a8]' : 'digits'}>#{e.seq}</span>
                  <span className="text-[13px] text-digit-dim">{when(e.at)}</span>
                  <span className="text-[#dbe5e0] max-sm:order-last max-sm:col-span-full sm:truncate">
                    {
                      {
                        scan: 'Scanned',
                        weight: 'Weighed',
                        weight_unsaved: 'Not saved',
                        photo: 'Photo',
                        run: 'Machine run',
                        value: 'Read',
                        file: 'File',
                        display: 'Display',
                        temperature: 'Incubator',
                        plate_label: 'Plate label',
                        label: `Sticker for #${e.value}, ${e.unit}`,
                      }[e.type]
                    }{' '}
                    {e.type !== 'label' && e.value !== undefined && e.value !== null && (
                      <span className={broken.has(e.seq) ? 'font-mono text-[#ffb4a8] line-through' : 'digits'}>
                        {num(e.value, places[e.unit ?? ''] ?? 0)} {e.type === 'photo' ? (e.value === 1 ? 'spot' : 'spots') : e.unit}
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
                      className="flex items-center gap-1.5 rounded-md px-2 py-0.5 text-[13px] text-[#ffb4a8] hover:bg-glass-2 max-sm:min-h-10"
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
                data-good={good}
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
  const [value, setValue] = useState(''),
    [busy, setBusy] = useState(false)
  const say = useToast()
  const ready = value.trim() !== '' && !Number.isNaN(Number(value))
  const close = () => {
    setValue('')
    onClose()
  }
  const go = async (remove: boolean) => {
    setBusy(true)
    try {
      await send('POST', '/practice/edit-record', { boxId: event!.boxId, seq: event!.seq, value: Number(value) || 0, delete: remove })
      await queries.invalidateQueries()
      onDone()
      setValue('')
    } catch (e) {
      say((e as Error).message, true)
    } finally {
      setBusy(false)
    }
  }
  return (
    <Dialog open={event !== null} title={`Change record ${event?.seq ?? ''} in the database`} onClose={close}>
      <p className="text-soft">
        This skips the app and edits the stored data, the way someone with the database password could. The box signed{' '}
        <span className="font-mono text-ink">
          {event?.value} {event?.unit}
        </span>
        .
      </p>
      <form
        onSubmit={(e) => {
          e.preventDefault()
          if (ready) go(false)
        }}
      >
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
          <Button type="button" look="plain" disabled={busy} onClick={() => go(true)}>
            Delete the record
          </Button>
          <Button look="bad" busy={busy} disabled={!ready}>
            Change it
          </Button>
        </div>
      </form>
    </Dialog>
  )
}

function AddBox({ open, onClose }: { open: boolean; onClose: () => void }) {
  const [name, setName] = useState('Bench 3'),
    [place, setPlace] = useState('Chemistry lab'),
    [busy, setBusy] = useState(false)
  const say = useToast()
  const add = async (e: { preventDefault: () => void }) => {
    e.preventDefault()
    setBusy(true)
    try {
      await send('POST', '/boxes', { name, place })
      await queries.invalidateQueries()
      onClose()
    } catch (x) {
      say((x as Error).message, true)
    } finally {
      setBusy(false)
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
          <Button busy={busy} disabled={!name.trim() || !place.trim()}>
            Make a joining code
          </Button>
        </div>
      </form>
    </Dialog>
  )
}
