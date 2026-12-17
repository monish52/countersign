import { useMutation } from '@tanstack/react-query'
import { useState } from 'react'
import { type Entry, type Method, queries, send } from '../../api'
import { Button, SheetCrop, useToast } from '../../ui'

/** The reader says when it isn't sure. Nothing is compared until a person has looked. */
export function Unsure({
  id,
  entries,
  method,
  url,
  reader,
}: {
  id: string
  entries: Entry[]
  method: Method
  url?: string
  reader: string
}) {
  return (
    <section className="mb-6 rounded-[14px] border border-[#e3c98b] bg-warn-bg p-5">
      <h2 className="text-lg font-semibold">What does this say?</h2>
      <p className="mb-4 text-[#5d4310]">
        {reader} couldn't read {entries.length === 1 ? 'one entry' : `${entries.length} entries`} with confidence. Nothing is compared until
        a person confirms.
      </p>
      <div className="space-y-3">
        {entries.map((e) => (
          <ConfirmOne key={e.key} id={id} entry={e} label={method.fields.find((f) => f.key === e.key)!.label} url={url} />
        ))}
      </div>
    </section>
  )
}

function ConfirmOne({ id, entry, label, url }: { id: string; entry: Entry; label: string; url?: string }) {
  const [value, setValue] = useState(entry.value ?? '')
  const say = useToast()
  const save = useMutation({
    mutationFn: () => send('PUT', `/samples/${id}/entries/${entry.key}`, { value }),
    onSuccess: () => {
      queries.invalidateQueries()
      say(`${label} confirmed.`)
    },
    onError: (e) => say(e.message, true),
  })
  return (
    <form
      onSubmit={(e) => {
        e.preventDefault()
        save.mutate()
      }}
      className="grid grid-cols-[minmax(0,1fr)] items-end gap-4 sm:grid-cols-[minmax(0,320px)_minmax(0,220px)_auto]"
    >
      <SheetCrop url={url} box={entry.box} height={74} className="rounded-md border border-paper-line" />
      <label className="text-sm font-medium">
        {label}
        <input value={value} onChange={(e) => setValue(e.target.value)} className="field mt-1 font-mono" />
        <span className="mt-1 block font-normal text-[#5d4310]">Read at {Math.round(entry.confidence * 100)}% confidence</span>
      </label>
      <Button busy={save.isPending} className="mb-6 justify-self-start">
        That's right
      </Button>
    </form>
  )
}
