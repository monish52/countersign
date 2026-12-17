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
      lead="Choose a sample and do the test. The bench box signs each thing you do."
      actions={<Button onClick={() => setAdding(true)}>New sample</Button>}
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
                  <StatusPill status={s.status} />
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
      {samples.length === 0 && <p className="text-soft">Every sample has been tested. Add a new one to carry on.</p>}
      <NewSample open={adding} onClose={() => setAdding(false)} methods={methods} />
    </Page>
  )
}

export function NewSample({ open, onClose, methods }: { open: boolean; onClose: () => void; methods: Method[] }) {
  const [product, setProduct] = useState('Metformin 500 mg tablets'),
    [batch, setBatch] = useState('B-2612-31'),
    [methodId, setMethod] = useState('strength'),
    [error, setError] = useState('')
  const go = useNavigate()
  const add = async (e: { preventDefault: () => void }) => {
    e.preventDefault()
    try {
      const { id } = await send<{ id: string }>('POST', '/samples', { product, batch, methodId })
      await queries.invalidateQueries()
      onClose()
      go(`/bench/${id}`)
    } catch (x) {
      setError((x as Error).message)
    }
  }
  return (
    <Dialog open={open} title="New sample" onClose={onClose}>
      <form onSubmit={add} className="space-y-4">
        <label className="block text-sm font-medium">
          Product
          <input value={product} onChange={(e) => setProduct(e.target.value)} className="field mt-1 font-normal" />
        </label>
        <label className="block text-sm font-medium">
          Batch
          <input value={batch} onChange={(e) => setBatch(e.target.value)} className="field mt-1 font-mono font-normal" />
        </label>
        <label className="block text-sm font-medium">
          Test
          <select value={methodId} onChange={(e) => setMethod(e.target.value)} className="field mt-1 font-normal">
            {methods.map((m) => (
              <option key={m.id} value={m.id}>
                {m.name}
              </option>
            ))}
          </select>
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
          <Button>Add and open</Button>
        </div>
      </form>
    </Dialog>
  )
}
