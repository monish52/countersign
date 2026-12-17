import { useQuery } from '@tanstack/react-query'
import { Sparkles } from 'lucide-react'
import { useEffect, useState } from 'react'
import { call, clock, type Recipe, span, useLab } from '../api'
import { Button, Dialog, useTry } from '../ui'

type Draft = { reader: string; recipeId?: string; count?: number; batch?: string; urgent: boolean; dueIn?: number; missing: string[] }
const examples = ['12 strength tests for batch B-204, urgent, by 4 pm', '5 water content on batch K-77 within 6 hours']

export function NewOrder({ open, onClose }: { open: boolean; onClose: () => void }) {
  const lab = useLab()
  const recipes = useQuery({ queryKey: ['recipes'], queryFn: () => call<Recipe[]>('/recipes') }).data ?? []
  const [text, setText] = useState(''),
    [draft, setDraft] = useState<Draft | null>(null),
    [busy, setBusy] = useState(false),
    [adding, setAdding] = useState(false)
  const [form, setForm] = useState({ recipeId: 'strength', count: '6', batch: '', urgent: false, dueIn: '360' })
  const attempt = useTry()
  useEffect(() => {
    if (open) {
      setText('')
      setDraft(null)
      setForm({ recipeId: 'strength', count: '6', batch: '', urgent: false, dueIn: '360' })
    }
  }, [open])

  const read = async (words: string) => {
    setBusy(true)
    await attempt(async () => {
      const d = await call<Draft>('/orders/read', { text: words, now: lab.t })
      setDraft(d)
      // Anything it didn't find is left empty for a person, never guessed.
      setForm({
        recipeId: d.recipeId ?? '',
        count: d.count?.toString() ?? '',
        batch: d.batch ?? '',
        urgent: d.urgent,
        dueIn: d.dueIn ? Math.round(d.dueIn).toString() : '',
      })
    })
    setBusy(false)
  }
  const add = async (e: { preventDefault: () => void }) => {
    e.preventDefault()
    setAdding(true)
    if (
      await attempt(
        () =>
          call('/orders', {
            recipeId: form.recipeId,
            count: Number(form.count),
            batch: form.batch,
            urgent: form.urgent,
            dueIn: Number(form.dueIn),
          }),
        'Order added. The planner is already using it.',
      )
    )
      onClose()
    setAdding(false)
  }
  const set = (k: keyof typeof form, v: string | boolean) => setForm((f) => ({ ...f, [k]: v }))

  return (
    <Dialog open={open} title="New order" onClose={onClose}>
      <form
        onSubmit={(e) => {
          e.preventDefault()
          if (text.trim()) read(text)
        }}
      >
        <label className="block text-sm font-medium">
          Say it in your own words
          <span className="mt-1 flex gap-2">
            <input value={text} onChange={(e) => setText(e.target.value)} className="field font-normal" autoFocus />
            <Button busy={busy} disabled={!text.trim()}>
              <Sparkles size={15} />
              Read it
            </Button>
          </span>
        </label>
        <p className="mt-1.5 text-sm text-faint">
          Try:{' '}
          {examples.map((x, i) => (
            <span key={x}>
              {i > 0 && ' or '}
              <button
                type="button"
                onClick={() => {
                  setText(x)
                  read(x)
                }}
                className="text-pen underline-offset-2 hover:underline"
              >
                {x}
              </button>
            </span>
          ))}
        </p>
      </form>
      {draft && (
        <p
          role="status"
          className={`mt-3 rounded-lg px-3 py-2 text-sm ${draft.missing.length ? 'bg-warn-bg text-[#5d4310]' : 'bg-ok-bg text-[#0c5941]'}`}
        >
          {draft.missing.length
            ? `You didn't say ${draft.missing.join(' or ')}. Fill that in below.`
            : `Understood by the ${draft.reader === 'Claude' ? 'Claude reader' : 'simple reader'}. Check it, then add it.`}
        </p>
      )}
      <form onSubmit={add} className="mt-4 grid grid-cols-2 gap-4 border-t border-line pt-4">
        <label className="text-sm font-medium">
          Test
          <select required value={form.recipeId} onChange={(e) => set('recipeId', e.target.value)} className="field mt-1 font-normal">
            <option value="" disabled>
              Choose a test
            </option>
            {recipes.map((r) => (
              <option key={r.id} value={r.id}>
                {r.name}
              </option>
            ))}
          </select>
        </label>
        <label className="text-sm font-medium">
          Tubes
          <input
            required
            type="number"
            min={1}
            max={40}
            value={form.count}
            onChange={(e) => set('count', e.target.value)}
            className="field mt-1 font-mono font-normal"
          />
        </label>
        <label className="text-sm font-medium">
          Batch
          <input required value={form.batch} onChange={(e) => set('batch', e.target.value)} className="field mt-1 font-mono font-normal" />
        </label>
        <label className="text-sm font-medium">
          Due in (minutes)
          <input
            required
            type="number"
            min={30}
            max={2880}
            value={form.dueIn}
            onChange={(e) => set('dueIn', e.target.value)}
            className="field mt-1 font-mono font-normal"
          />
          <span className="mt-1 block font-normal text-faint">
            {Number(form.dueIn) > 0 ? `In ${span(Number(form.dueIn))}, at ${clock(lab.t + Number(form.dueIn))}` : ''}
          </span>
        </label>
        <label className="col-span-2 flex items-center gap-2 text-sm font-medium">
          <input
            type="checkbox"
            checked={form.urgent}
            onChange={(e) => set('urgent', e.target.checked)}
            className="size-4 accent-[var(--color-bad)]"
          />
          Urgent
        </label>
        <div className="col-span-2 flex justify-end gap-2">
          <Button type="button" look="ghost" onClick={onClose}>
            Cancel
          </Button>
          <Button busy={adding}>Add the order</Button>
        </div>
      </form>
    </Dialog>
  )
}
