import { ArrowRight } from 'lucide-react'
import type { ReactNode } from 'react'
import { signIn, usePeople } from './api'
import { Button, useToast } from './ui'

/** Tells an analyst whose turn it is now. In the practice lab, where one person plays everyone, one click carries on as them. */
export function HandOver({ children, className = '' }: { children: ReactNode; className?: string }) {
  const lab = usePeople()
  const say = useToast()
  const officer = lab?.people.find((p) => p.role === 'quality')
  const carryOn = async () => {
    try {
      await signIn(officer!.id, '1234')
      say(`You are now ${officer!.name}, ${officer!.title.toLowerCase()}.`)
    } catch (e) {
      say((e as Error).message, true)
    }
  }
  return (
    <div className={`flex flex-wrap items-center justify-between gap-3 rounded-xl bg-[#dfe6fa] px-4 py-3 text-pen-deep ${className}`}>
      <p>
        <b className="font-medium">Next:</b> {children}
      </p>
      {lab?.practice && officer && (
        <Button onClick={carryOn}>
          Continue as {officer.name}
          <ArrowRight size={15} />
        </Button>
      )}
    </div>
  )
}
