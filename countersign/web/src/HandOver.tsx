import { ArrowRight } from 'lucide-react'
import { type ReactNode, useState } from 'react'
import { signIn, usePeople } from './api'
import { Button, useToast } from './ui'

/** A test belongs to the person doing it. In the practice lab one click carries on as them. */
export function NotYours({ name }: { name: string }) {
  const lab = usePeople()
  const say = useToast()
  const [busy, setBusy] = useState(false)
  const person = lab?.people.find((p) => p.name === name)
  return (
    <div
      data-guide="step"
      className="mt-5 flex flex-wrap items-center justify-between gap-3 rounded-xl bg-[#dfe6fa] px-4 py-3 text-pen-deep"
    >
      <p>{name} is doing this test, so only they can add to it.</p>
      {lab?.practice && person && (
        <Button
          busy={busy}
          onClick={() => {
            setBusy(true)
            signIn(person.id, '1234')
              .then(
                () => say(`You are now ${name}.`),
                (e: Error) => say(e.message, true),
              )
              .finally(() => setBusy(false))
          }}
        >
          Continue as {name}
          <ArrowRight size={15} />
        </Button>
      )}
    </div>
  )
}

/** Tells an analyst whose turn it is now. In the practice lab, where one person plays everyone, one click carries on as them. */
export function HandOver({ children, className = '' }: { children: ReactNode; className?: string }) {
  const lab = usePeople()
  const say = useToast()
  const [busy, setBusy] = useState(false)
  const officer = lab?.people.find((p) => p.role === 'quality')
  const carryOn = async () => {
    setBusy(true)
    try {
      await signIn(officer!.id, '1234')
      say(`You are now ${officer!.name}, ${officer!.title.toLowerCase()}.`)
    } catch (e) {
      say((e as Error).message, true)
    } finally {
      setBusy(false)
    }
  }
  return (
    <div className={`flex flex-wrap items-center justify-between gap-3 rounded-xl bg-[#dfe6fa] px-4 py-3 text-pen-deep ${className}`}>
      <p>
        <b className="font-medium">Next:</b> {children}
      </p>
      {lab?.practice && officer && (
        <Button onClick={carryOn} busy={busy}>
          Continue as {officer.name}
          <ArrowRight size={15} />
        </Button>
      )}
    </div>
  )
}
