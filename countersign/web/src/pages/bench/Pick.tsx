import { ArrowRight } from 'lucide-react'
import { motion } from 'motion/react'
import { useState } from 'react'
import { Link, useNavigate } from 'react-router-dom'
import { type Method, queries, type SampleLine, send, useGet, useSetup } from '../../api'
import { Button, Dialog, Loading, Page, StatusPill } from '../../ui'

export function Pick() {
  const { data: all, error } = useGet<SampleLine[]>('/samples')
  const samples = (all ?? []).filter((s) => s.status === 'waiting' || s.status === 'testing')
  const methods = useSetup()?.methods ?? []
  const [adding, setAdding] = useState(false)
  if (!all) return <Loading error={error} />
  return (
    <Page
      title="Bench"
      lead="Choose a test and do the work. The machines send their own readings."
      actions={<Button onClick={() => setAdding(true)}>Start a new test</Button>}
    >
      <div className="grid gap-4 sm:grid-cols-2 xl:grid-cols-3">
        {samples.map((s, i) => {
          const m = methods.find((x) => x.id === s.methodId)
          return (
            <motion.div key={s.id} initial={{ opacity: 0, y: 10 }} animate={{ opacity: 1, y: 0 }} transition={{ delay: i * 0.05 }}>
              <Link
                to={`/bench/${s.id}`}
                className="card group flex h-full flex-col p-5 transition-[border-color,translate] duration-150 hover:-translate-y-0.5 hover:border-ink"
              >
                <div className="flex items-center justify-between">
                  <span className="font-mono text-sm">{s.id}</span>
                  <span className="flex items-center gap-2">
                    {s.onPaper && <span className="text-[13px] text-soft">On paper</span>}
                    <StatusPill status={s.status} />
                  </span>
                </div>
                <h2 className="mt-4 text-xl font-semibold">{m?.name}</h2>
                <p className="text-soft">{m?.plain}</p>
                <p className="mt-4 flex items-center justify-between border-t border-line pt-3 text-sm text-soft">
                  {s.product}
                  <ArrowRight size={17} className="transition-transform group-hover:translate-x-1" />
                </p>
              </Link>
            </motion.div>
          )
        })}
      </div>
      {samples.length === 0 && <p className="text-soft">Nothing is waiting. Start a new test to carry on.</p>}
      <NewSample open={adding} onClose={() => setAdding(false)} methods={methods} />
    </Page>
  )
}

/** What is usually tested with each test, so a new one can be added with two clicks. */
const usual: Record<string, [product: string, batch: string]> = {
  'air-plate': ['Filling room 2, air plate', 'AIR'],
  leak: ['Filling cabinet 1, glove 4', 'GLOVE-4'],
  acidity: ['Cough syrup 100 ml', 'SY-2612-08'],
  purity: ['Purified water, tap 3', 'WATER-3'],
}

export function NewSample({ open, onClose, methods }: { open: boolean; onClose: () => void; methods: Method[] }) {
  const [methodId, setMethod] = useState('air-plate')
  return (
    <Dialog open={open} title="Start a new test" onClose={onClose}>
      <label className="block text-sm font-medium">
        Test
        <select value={methodId} onChange={(e) => setMethod(e.target.value)} className="field mt-1 font-normal">
          {methods
            .filter((m) => m.id !== 'germs')
            .map((m) => (
              <option key={m.id} value={m.id}>
                {m.name}
              </option>
            ))}
        </select>
        <span className="mt-1 block font-normal text-soft">{methods.find((m) => m.id === methodId)?.plain}</span>
      </label>
      <What key={methodId} methodId={methodId} onClose={onClose} />
    </Dialog>
  )
}

function What({ methodId, onClose }: { methodId: string; onClose: () => void }) {
  const [usualProduct, usualBatch] = usual[methodId] ?? ['Metformin 500 mg tablets', 'B-2612-31']
  const [product, setProduct] = useState(usualProduct),
    // Every visitor gets the same suggestion, so a short ending keeps their batches apart.
    [batch, setBatch] = useState(() => `${usualBatch}-${Math.floor(100 + Math.random() * 900)}`),
    [error, setError] = useState(''),
    [busy, setBusy] = useState(false)
  const go = useNavigate()
  const add = async (e: { preventDefault: () => void }) => {
    e.preventDefault()
    setBusy(true)
    try {
      const { id } = await send<{ id: string }>('POST', '/samples', { product, batch, methodId })
      await queries.invalidateQueries()
      onClose()
      go(`/bench/${id}`)
    } catch (x) {
      setError((x as Error).message)
    } finally {
      setBusy(false)
    }
  }
  return (
    <form onSubmit={add} className="mt-4 space-y-4">
      <label className="block text-sm font-medium">
        What is being tested
        <input value={product} onChange={(e) => setProduct(e.target.value)} className="field mt-1 font-normal" />
      </label>
      <label className="block text-sm font-medium">
        Batch or number
        <input value={batch} onChange={(e) => setBatch(e.target.value)} className="field mt-1 font-mono font-normal" />
      </label>
      {error && (
        <p role="alert" className="text-sm text-bad">
          {error}
        </p>
      )}
      <div className="flex justify-end gap-2">
        <Button type="button" look="ghost" onClick={onClose}>
          Cancel
        </Button>
        <Button busy={busy}>Start the test</Button>
      </div>
    </form>
  )
}
