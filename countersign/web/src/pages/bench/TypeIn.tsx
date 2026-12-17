import { useState } from 'react'
import type { Step } from '../../api'
import { Button } from '../../ui'

/** The last way in, for a machine that is broken or has no way out. */
export function TypeIn({ step, onType }: { step: Step; onType: (value: number) => Promise<unknown> }) {
  const [open, setOpen] = useState(false),
    [value, setValue] = useState(''),
    [busy, setBusy] = useState(false)
  const isNumber = Number.isFinite(Number(value))
  if (!open)
    return (
      <p className="mt-3 text-sm text-soft">
        Is the machine not working?{' '}
        <button onClick={() => setOpen(true)} className="text-pen hover:underline">
          Type the number instead
        </button>
      </p>
    )
  return (
    <form
      onSubmit={async (e) => {
        e.preventDefault()
        setBusy(true)
        await onType(Number(value))
        setBusy(false)
      }}
      className="card mt-3 flex flex-wrap items-end gap-3 p-4"
    >
      <label className="text-sm font-medium">
        {step.unit ? `What does it say, in ${step.unit}?` : 'What does it say?'}
        <input
          value={value}
          onChange={(e) => setValue(e.target.value)}
          inputMode="decimal"
          className="field mt-1 max-w-44 font-mono"
          autoFocus
        />
      </label>
      <Button busy={busy} disabled={!value.trim() || !isNumber}>
        Use this number
      </Button>
      <Button type="button" look="ghost" onClick={() => setOpen(false)}>
        Cancel
      </Button>
      {!isNumber && (
        <p role="alert" className="w-full text-sm text-bad">
          Write it with digits and a dot, like 5.02.
        </p>
      )}
      <p className="w-full text-sm text-warn">It will be marked as typed by hand, because no machine can confirm it.</p>
    </form>
  )
}
