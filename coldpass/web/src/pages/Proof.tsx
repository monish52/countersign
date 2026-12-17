import { keepPreviousData, useQuery } from '@tanstack/react-query'
import { ShieldAlert, ShieldCheck, ThermometerSnowflake } from 'lucide-react'
import { motion } from 'motion/react'
import { useState } from 'react'
import { Link } from 'react-router-dom'
import { type BagFull, bags, call, rupees, useNetwork } from '../api'
import { BagIcon } from '../parts'
import { Button, Page, useTry } from '../ui'

type Check = { count: number; more: number; problems: { device: string; seq: number; detail: string }[] }

export default function Proof() {
  const n = useNetwork(),
    attempt = useTry()
  const [result, setResult] = useState<Check | null>(null),
    [busy, setBusy] = useState(false)
  const check = async () => {
    setBusy(true)
    if (!(await attempt(async () => setResult(await call<Check>('/records/verify', {}))))) setResult(null)
    setBusy(false)
  }
  return (
    <Page
      title="One bag, two endings"
      lead="A ward often sends a bag back unused. Out for more than 30 minutes with no proof, it goes in the bin, even if it never got warm."
    >
      <div className="grid gap-5 lg:grid-cols-2">
        <Ending inBox={false} wards={n.wards} />
        <Ending inBox wards={n.wards} />
      </div>
      <p className="mt-4 text-sm text-soft">
        Why this matters: one large hospital near Delhi threw away about 360 of 24,000 bags a year under its 30-minute rule. A ₹30
        colour-changing sticker can do this job for a single trip, so it is the real rival here. The sticker covers one trip, and only the
        person holding the bag can see it.
      </p>
      <section className="card mt-8 p-6">
        <h2 className="text-xl font-semibold">Has anyone changed the records?</h2>
        <p className="mb-4 max-w-[68ch] text-soft">
          Every fridge and box signs its readings with its own key and numbers them. Open any bag and click a reading to change it, then
          check here.
        </p>
        <Button onClick={check} busy={busy}>
          <ShieldCheck size={16} />
          Check every signature
        </Button>
        {result && (
          <motion.div
            role="status"
            initial={{ opacity: 0, y: 8 }}
            animate={{ opacity: 1, y: 0 }}
            className={`mt-4 rounded-xl px-4 py-3 ${result.problems.length ? 'bg-bad-bg text-[#8f1d17]' : 'bg-ok-bg text-[#0c5941]'}`}
          >
            <p className="flex items-center gap-2 font-medium">
              {result.problems.length ? <ShieldAlert size={18} /> : <ShieldCheck size={18} />}
              {result.problems.length
                ? `${result.problems.length + result.more} of ${result.count.toLocaleString('en-IN')} records don't fit.`
                : `All ${result.count.toLocaleString('en-IN')} records are exactly as the devices signed them.`}
            </p>
            {result.problems.length > 0 && (
              <ul className="mt-2 space-y-1 text-[15px]">
                {result.problems.map((p) => (
                  <li key={p.device + p.seq + p.detail}>
                    {p.device}: {p.detail}
                  </li>
                ))}
              </ul>
            )}
          </motion.div>
        )}
      </section>
    </Page>
  )
}

function Ending({ inBox, wards }: { inBox: boolean; wards: number }) {
  const attempt = useTry()
  const [id, setId] = useState<number | null>(null),
    [busy, setBusy] = useState(false)
  const { data } = useQuery({
    queryKey: ['bag', String(id)],
    queryFn: () => call<BagFull>(`/bags/${id}`),
    enabled: id !== null,
    placeholderData: keepPreviousData,
  })
  const go = async () => {
    setBusy(true)
    await attempt(async () => {
      const { code } = await call<{ code: string }>('/ward/return', { inBox })
      setId(Number(code.slice(2)))
    })
    setBusy(false)
  }
  const saved = inBox && data
  return (
    <section
      className={`overflow-hidden rounded-[14px] border ${inBox ? 'border-glass bg-glass text-[#e6eeea]' : 'border-paper-line bg-paper'}`}
    >
      <div className="p-6">
        <h2 className={`flex items-center gap-2 text-xl font-semibold ${inBox ? 'text-white' : ''}`}>
          {inBox && <ThermometerSnowflake size={20} className="text-digit" />}
          {inBox ? 'Back in a ward box' : "Back in someone's hands"}
        </h2>
        <p className={inBox ? 'text-[#cfdad5]' : 'text-soft'}>
          {inBox
            ? 'A small cool box with a sensor goes to the ward with the bag.'
            : 'The nurse says it was in the fridge. Nobody can show it.'}
        </p>
      </div>
      <div className="grid h-44 place-items-center">
        {data ? (
          <motion.div
            key={data.bag.id}
            initial={{ y: -60, opacity: 0 }}
            animate={saved ? { y: 0, opacity: 1 } : { y: [-60, 0, 0, 70], opacity: [0, 1, 1, 0.25], rotate: [0, 0, 0, 24] }}
            transition={{ duration: saved ? 0.5 : 1.8, times: saved ? undefined : [0, 0.3, 0.6, 1] }}
          >
            <BagIcon kind="red" level={Math.max(0.1, data.bag.left / data.bag.life)} size={110} />
          </motion.div>
        ) : (
          <span className={inBox ? 'text-digit-dim' : 'text-faint'}>
            {wards > 0
              ? `${bags(wards)} ${wards === 1 ? 'is' : 'are'} in wards right now`
              : 'No ward has a bag yet. One will in a few minutes.'}
          </span>
        )}
      </div>
      <div
        className={`flex min-h-[92px] flex-wrap items-center justify-between gap-3 border-t p-5 ${inBox ? 'border-glass-line' : 'border-paper-line'}`}
      >
        <p aria-live="polite" className="min-w-0 flex-1 text-[15px]">
          {data ? (
            saved ? (
              <>
                <b className="font-medium text-digit">Back on the shelf.</b> {data.bag.code} can still help someone.{' '}
                <Link to={`/bags/${data.bag.id}`} className="underline">
                  See its passport
                </Link>
              </>
            ) : (
              <>
                <b className="font-medium text-bad">Thrown away.</b> {data.bag.code} was probably fine. {rupees(1550)} gone, and a donor's
                gift.
              </>
            )
          ) : (
            ''
          )}
        </p>
        <button
          onClick={go}
          disabled={busy || wards === 0}
          className={`min-h-9 rounded-[9px] px-3.5 max-sm:min-h-10 text-sm font-medium disabled:opacity-50 ${inBox ? 'bg-digit text-ink' : 'border border-[#b4a97c] bg-white hover:border-ink'}`}
        >
          Send one back
        </button>
      </div>
    </section>
  )
}
