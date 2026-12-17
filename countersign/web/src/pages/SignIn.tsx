import { Check, Loader2, X } from 'lucide-react'
import { motion } from 'motion/react'
import { useEffect, useState } from 'react'
import { useLocation, useNavigate } from 'react-router-dom'
import { type Lab, signIn, useGet } from '../api'
import { Face, Mark } from '../Shell'
import { Button } from '../ui'

/** Three readings as they arrive. The middle one failed, and nobody said why it was left out. */
const story = [
  { machine: 'pH meter', value: '5.02', unit: 'pH', ok: true, label: 'Used' },
  { machine: 'Glove leak tester', value: '88.4', unit: 'Pa', ok: false, label: 'No reason given' },
  { machine: 'Glove leak tester', value: '11.2', unit: 'Pa', ok: true, label: 'Used' },
]

export default function SignInPage() {
  const { data: lab, error: noLab, refetch } = useGet<Lab>('/people')
  const [who, setWho] = useState('farah'),
    [typed, setPin] = useState<string | null>(null)
  const pin = typed ?? (lab?.practice ? '1234' : '')
  const [error, setError] = useState(''),
    [busy, setBusy] = useState(false)
  const go = useNavigate()
  const back = (useLocation().state as { back?: string } | null)?.back ?? '/' // the page that was asked for before signing in
  useEffect(() => void (document.title = 'Sign in · Countersign'), [])
  const submit = async (e: { preventDefault: () => void }) => {
    e.preventDefault()
    setBusy(true)
    setError('')
    try {
      await signIn(who, pin)
      go(back, { replace: true })
    } catch (x) {
      setError((x as Error).message)
    } finally {
      setBusy(false)
    }
  }
  return (
    <div className="grid min-h-dvh lg:grid-cols-[1.15fr_1fr]">
      <section className="flex flex-col justify-between bg-glass p-12 text-white max-lg:hidden">
        <div className="flex items-center gap-3 font-display text-xl font-semibold">
          <Mark size={34} />
          Countersign
        </div>
        <div>
          <h1 className="max-w-[15ch] text-[clamp(40px,4.6vw,66px)] leading-[1.02] font-semibold">
            Every reading, straight from the machine.
          </h1>
          <ul className="mt-12 max-w-[560px] space-y-3">
            {story.map((s, i) => (
              <motion.li
                key={i}
                initial={{ opacity: 0, x: -24 }}
                animate={{ opacity: 1, x: 0 }}
                transition={{ delay: 0.15 + i * 0.35 }}
                className="flex flex-wrap items-center justify-between gap-x-6 gap-y-1 rounded-xl border border-glass-line bg-glass-2 px-5 py-3.5"
              >
                <span>
                  <span className="block text-sm text-digit-dim">{s.machine}</span>
                  <span className="digits text-2xl">{s.value}</span> <span className="text-sm text-digit-dim">{s.unit}</span>
                </span>
                <span className="flex items-center gap-2 text-[15px]">
                  {s.label}
                  <span className={`grid size-7 place-items-center rounded-full ${s.ok ? 'bg-ok' : 'bg-bad'}`}>
                    {s.ok ? <Check size={15} /> : <X size={15} />}
                  </span>
                </span>
              </motion.li>
            ))}
          </ul>
        </div>
        <p className="max-w-[52ch] text-[#b9c7c1]">
          A small box plugs into the lab's machines and records each reading as it happens. A quality officer sees them all, including the
          ones nobody used, and decides.
        </p>
      </section>
      <main className="grid place-items-center p-8">
        <form onSubmit={submit} className="w-full max-w-sm">
          <div className="mb-8 flex items-center gap-3 font-display text-xl font-semibold lg:hidden">
            <Mark />
            Countersign
          </div>
          <p className="mb-6 text-soft lg:hidden">
            A small box plugs into the lab's machines and records every reading, including the ones nobody used. A quality officer decides.
          </p>
          <h2 className="text-2xl font-semibold">Who is working?</h2>
          {back !== '/' && <p className="mt-1 text-soft">Sign in to open the page you asked for.</p>}
          {lab?.practice && <p className="mt-1 text-soft">This is a practice lab, so you can be anyone. Farah sees the most.</p>}
          <div role="radiogroup" aria-label="Person" className="mt-5 space-y-2">
            {!lab && !noLab && (
              <div role="status" className="grid h-[330px] place-content-center justify-items-center gap-3 text-center text-faint">
                <span className="late">
                  <Loader2 className="animate-spin" aria-label="Loading" />
                </span>
                <p className="late [animation-delay:2s]">Waking the server up. The first visit takes about 15 seconds.</p>
              </div>
            )}
            {!lab && noLab && (
              <div role="alert" className="rounded-xl bg-bad-bg px-4 py-3 text-bad">
                <p>{noLab.message}</p>
                <Button type="button" look="plain" className="mt-3" onClick={() => refetch()}>
                  Try again
                </Button>
              </div>
            )}
            {lab?.people.map((p) => (
              <label
                key={p.id}
                className={`flex cursor-pointer items-center gap-3 rounded-xl border px-3 py-2.5 transition-colors has-focus-visible:outline-2 has-focus-visible:outline-pen ${who === p.id ? 'border-pen bg-white' : 'border-line bg-card hover:border-ink/40'}`}
              >
                <input type="radio" name="who" className="sr-only" checked={who === p.id} onChange={() => setWho(p.id)} />
                <Face name={p.name} />
                <span className="leading-tight">
                  <span className="block font-medium">{p.name}</span>
                  <span className="text-sm text-faint">{p.title}</span>
                </span>
                {who === p.id && <Check size={18} className="ml-auto text-pen" />}
              </label>
            ))}
          </div>
          <label className="mt-5 block text-sm font-medium">
            PIN
            <input
              type="password"
              inputMode="numeric"
              value={pin}
              onChange={(e) => setPin(e.target.value)}
              className="field mt-1 font-mono tracking-[.3em]"
            />
          </label>
          {lab?.practice && <p className="mt-1.5 text-sm text-faint">Everyone's PIN is 1234. It is filled in for you.</p>}
          {error && (
            <p role="alert" className="mt-3 rounded-lg bg-bad-bg px-3 py-2 text-sm text-bad">
              {error}
            </p>
          )}
          <Button busy={busy} disabled={!lab || !pin} className="mt-5 min-h-11 w-full">
            Sign in
          </Button>
        </form>
      </main>
    </div>
  )
}
