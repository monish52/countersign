import { Check, X } from 'lucide-react'
import { motion } from 'motion/react'
import { useState } from 'react'
import { useNavigate } from 'react-router-dom'
import { signIn, usePeople } from '../api'
import { Face, Mark } from '../Shell'
import { Button } from '../ui'

const story = [
  { paper: '50.12 mg', device: '50.12', unit: 'mg', ok: true },
  { paper: '2 colonies', device: '17', unit: 'colonies', ok: false },
  { paper: '99.6 %', device: '99.6', unit: '%', ok: true },
]

export default function SignInPage() {
  const lab = usePeople(),
    people = lab?.people ?? []
  const [who, setWho] = useState('farah'),
    [typed, setPin] = useState<string | null>(null)
  const pin = typed ?? (lab?.practice ? '1234' : '')
  const [error, setError] = useState(''),
    [busy, setBusy] = useState(false)
  const go = useNavigate()
  const submit = async (e: { preventDefault: () => void }) => {
    e.preventDefault()
    setBusy(true)
    setError('')
    try {
      await signIn(who, pin)
      go('/')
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
          <h1 className="max-w-[14ch] text-[clamp(40px,4.6vw,66px)] leading-[1.02] font-semibold">
            The paper has to agree with the machine.
          </h1>
          <div className="mt-12 max-w-[560px] space-y-3">
            {story.map((s, i) => (
              <div key={i} className="grid grid-cols-[1fr_56px_1fr] items-center">
                <motion.div
                  initial={{ opacity: 0, x: -24 }}
                  animate={{ opacity: 1, x: 0 }}
                  transition={{ delay: 0.15 + i * 0.35 }}
                  className="paper px-5 py-2.5 font-hand text-xl"
                >
                  {s.paper}
                </motion.div>
                <motion.div
                  initial={{ scale: 0 }}
                  animate={{ scale: 1 }}
                  transition={{ delay: 0.55 + i * 0.35, type: 'spring', stiffness: 420, damping: 18 }}
                  className={`mx-auto grid size-8 place-items-center rounded-full ${s.ok ? 'bg-ok' : 'bg-bad'}`}
                >
                  {s.ok ? <Check size={17} /> : <X size={17} />}
                </motion.div>
                <motion.div
                  initial={{ opacity: 0, x: 24 }}
                  animate={{ opacity: 1, x: 0 }}
                  transition={{ delay: 0.3 + i * 0.35 }}
                  className="rounded-xl border border-glass-line bg-glass-2 px-5 py-3"
                >
                  <span className="digits text-xl">{s.device}</span> <span className="text-sm text-digit-dim">{s.unit}</span>
                </motion.div>
              </div>
            ))}
          </div>
        </div>
        <p className="max-w-[52ch] text-[#b9c7c1]">
          A small box on the lab bench signs what really happened. Countersign compares it with the handwriting. A person decides.
        </p>
      </section>
      <main className="grid place-items-center p-8">
        <form onSubmit={submit} className="w-full max-w-sm">
          <div className="mb-8 flex items-center gap-3 font-display text-xl font-semibold lg:hidden">
            <Mark />
            Countersign
          </div>
          <h2 className="text-2xl font-semibold">Who is working?</h2>
          <div role="radiogroup" aria-label="Person" className="mt-5 space-y-2">
            {people.map((p) => (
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
          {lab?.practice && <p className="mt-1.5 text-sm text-faint">Practice lab. Everyone's PIN is 1234.</p>}
          {error && (
            <p role="alert" className="mt-3 rounded-lg bg-bad-bg px-3 py-2 text-sm text-bad">
              {error}
            </p>
          )}
          <Button busy={busy} className="mt-5 min-h-11 w-full">
            Sign in
          </Button>
        </form>
      </main>
    </div>
  )
}
