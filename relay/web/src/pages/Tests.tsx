import { useQuery } from '@tanstack/react-query'
import { GripVertical, Plus, X } from 'lucide-react'
import { Reorder } from 'motion/react'
import { useState } from 'react'
import { call, colorOf, kinds, queries, type Recipe, span, useLab } from '../api'
import { Button, Page, useTry } from '../ui'

type Draft = { key: number; kind: string; minutes: number }
const usual: Record<string, number> = { scale: 4, prep: 20, warm: 60, tester: 30 }

/** A test is a list of steps. Build one by dragging, and the planner can run it straight away. */
export default function Tests() {
  const recipes = useQuery({ queryKey: ['recipes'], queryFn: () => call<Recipe[]>('/recipes') }).data ?? []
  const lab = useLab()
  const [name, setName] = useState(''),
    [steps, setSteps] = useState<Draft[]>([]),
    [saving, setSaving] = useState(false)
  const attempt = useTry()
  const add = (kind: string) => setSteps((s) => [...s, { key: Date.now() + Math.random(), kind, minutes: usual[kind] }])
  const save = async () => {
    setSaving(true)
    if (
      await attempt(
        () => call('/recipes', { name, steps: steps.map(({ kind, minutes }) => ({ kind, minutes })) }),
        `${name} is ready to use in an order.`,
      )
    ) {
      setName('')
      setSteps([])
      queries.invalidateQueries({ queryKey: ['recipes'] })
    }
    setSaving(false)
  }
  const helpers = lab.stations.filter((x) => steps.some((s) => s.kind === x.kind)).length
  const total = (r: { minutes: number }[]) => r.reduce((a, s) => a + s.minutes, 0)
  return (
    <Page title="Tests" lead="Each test is a list of steps. The planner reads the list, so a new test needs no new code.">
      <div className="grid items-start gap-6 lg:grid-cols-[minmax(0,1fr)_minmax(0,1fr)]">
        <section className="space-y-3">
          {recipes.map((r) => (
            <article key={r.id} className="card p-5">
              <div className="flex items-baseline justify-between">
                <h2 className="flex items-center gap-2 text-lg font-semibold">
                  <span className="size-3 rounded-full" style={{ background: colorOf(r.id) }} />
                  {r.name}
                </h2>
                <span className="text-sm text-soft">{span(total(r.steps))} of work</span>
              </div>
              <ol className="mt-3 flex flex-wrap items-center gap-2 text-sm">
                {r.steps.map((s, i) => (
                  <li key={i} className="flex items-center gap-2">
                    {i > 0 && <span className="h-px w-4 bg-[#9aa8a1]" />}
                    <span className="rounded-lg border border-line bg-white px-3 py-1.5">
                      {kinds[s.kind]} <span className="font-mono text-faint">{s.minutes} min</span>
                    </span>
                  </li>
                ))}
              </ol>
            </article>
          ))}
        </section>
        <section className="card p-5">
          <h2 className="text-lg font-semibold">Build a test</h2>
          <label className="mt-3 block text-sm font-medium">
            Name
            <input value={name} onChange={(e) => setName(e.target.value)} className="field mt-1 font-normal" />
          </label>
          <p className="mt-4 mb-2 text-sm font-medium">Add a step</p>
          <div className="flex flex-wrap gap-2">
            {Object.entries(kinds).map(([k, t]) => (
              <Button key={k} look="plain" onClick={() => add(k)}>
                <Plus size={14} />
                {t}
              </Button>
            ))}
          </div>
          <Reorder.Group axis="y" values={steps} onReorder={setSteps} className="mt-4 space-y-2">
            {steps.map((s, i) => (
              <Reorder.Item
                key={s.key}
                value={s}
                className="flex cursor-grab items-center gap-3 rounded-xl border border-line bg-white px-3 py-2 active:cursor-grabbing"
              >
                <GripVertical size={16} className="text-faint" />
                <span className="w-5 font-mono text-sm text-faint">{i + 1}</span>
                <span className="flex-1 font-medium">{kinds[s.kind]}</span>
                <label className="flex items-center gap-2 text-sm text-soft">
                  <input
                    type="number"
                    min={1}
                    max={600}
                    value={s.minutes || ''}
                    onPointerDown={(e) => e.stopPropagation()}
                    onChange={(e) => setSteps((l) => l.map((x) => (x.key === s.key ? { ...x, minutes: Number(e.target.value) } : x)))}
                    className="field w-20! py-1! font-mono"
                    aria-label={`Minutes for step ${i + 1}`}
                  />
                  min
                </label>
                <button
                  aria-label={`Remove step ${i + 1}`}
                  onClick={() => setSteps((l) => l.filter((x) => x.key !== s.key))}
                  className="grid size-8 place-items-center rounded-md text-soft hover:bg-ink/7 max-sm:size-10"
                >
                  <X size={15} />
                </button>
              </Reorder.Item>
            ))}
          </Reorder.Group>
          {steps.length === 0 ? (
            <p className="rounded-xl border-2 border-dashed border-line px-4 py-6 text-center text-soft">
              Add steps, then drag them into order.
            </p>
          ) : (
            <p className="mt-3 text-sm text-soft">
              {span(total(steps))} of work for each tube. {helpers === 1 ? '1 station' : `${helpers} stations`} can help.
            </p>
          )}
          <Button className="mt-4 w-full" busy={saving} disabled={!name.trim() || steps.length === 0} onClick={save}>
            Save the test
          </Button>
        </section>
      </div>
    </Page>
  )
}
