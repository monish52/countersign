import { useQuery } from '@tanstack/react-query'
import { ArrowLeft, Printer, ShieldAlert, ShieldCheck } from 'lucide-react'
import { motion } from 'motion/react'
import { useState } from 'react'
import { useNavigate, useParams } from 'react-router-dom'
import { type BagFull, call, clock, date, daysText, type Leg, queries, type Reading, Refused, siteName, span, useNetwork } from '../api'
import { BagIcon, levelOf, TempChart } from '../parts'
import { Button, Dialog, Page, useTry } from '../ui'

export default function BagPage() {
  const { id = '' } = useParams()
  const n = useNetwork(),
    go = useNavigate(),
    attempt = useTry()
  const { data: d, error } = useQuery({ queryKey: ['bag', id], queryFn: () => call<BagFull>(`/bags/${id}`), refetchInterval: 2500 })
  const [target, setTarget] = useState<{ leg: Leg; r: Reading } | null>(null),
    [value, setValue] = useState('')
  const back = (
    <Button look="ghost" onClick={() => go(-1)}>
      <ArrowLeft size={16} />
      Back
    </Button>
  )
  if (error instanceof Refused && error.status === 404)
    return (
      <Page title="This bag is gone" lead="It was used, or thrown away, more than a day ago." actions={back}>
        <span />
      </Page>
    )
  if (error && !d)
    return (
      <Page title="The passport couldn't be loaded" lead={error.message} actions={back}>
        <span />
      </Page>
    )
  if (!d) return <p className="p-10 text-center text-soft">Opening the passport</p>
  const { bag: b, passport: p } = d
  const when = (t: number) => `${date(n, t)} ${clock(n, t)}`
  const state = {
    stored: `On the shelf in ${b.place}`,
    travelling: `On the road in ${b.place}`,
    ward: `In a ward at ${siteName(n, b.site)}`,
    used: d.endWhy,
    expired: d.endWhy,
    discarded: d.endWhy,
  }[b.state]
  const tamper = async () => {
    if (
      await attempt(
        () => call('/records/tamper', { device: target!.leg.place, seq: target!.r.seq, value: Number(value) }),
        'The stored reading was changed.',
      )
    ) {
      setTarget(null)
      setValue('')
      queries.invalidateQueries()
    }
  }
  const decide = (release: boolean) =>
    attempt(async () => {
      await call(`/bags/${b.id}/decide`, { release })
      queries.invalidateQueries()
    })

  return (
    <Page
      title={`Passport for ${b.code}`}
      lead={`${state}. ${b.kind === 'red' ? 'Red cells' : 'Platelets'}, group ${b.group}. Given on ${date(n, b.born)}, ${b.left > 0 ? `${daysText(b.left)} left` : 'past its date'}.`}
      actions={
        <>
          {back}
          <Button look="plain" onClick={() => print()}>
            <Printer size={16} />
            Print it
          </Button>
        </>
      }
    >
      <motion.section
        key={String(p.proven)}
        initial={{ opacity: 0, scale: 0.985 }}
        animate={{ opacity: 1, scale: 1 }}
        className={`mb-6 flex flex-wrap items-center gap-5 rounded-[14px] px-6 py-5 text-white ${!p.proven ? 'bg-bad' : p.accepted.length ? 'bg-ink' : 'bg-ok'}`}
      >
        <span className="rounded-xl bg-white px-3 py-2">
          <BagIcon kind={b.kind} level={levelOf(b)} size={58} held={!!b.held} />
        </span>
        <div className="min-w-0 flex-1">
          <h2 className="flex items-center gap-2 text-2xl font-semibold">
            {p.proven ? <ShieldCheck /> : <ShieldAlert />}
            {!p.proven
              ? 'The proof has a hole in it'
              : p.accepted.length
                ? `Released by a medical officer on ${when(p.releasedAt!)}`
                : 'Cold the whole way, and every record fits'}
          </h2>
          {p.proven && p.accepted.length > 0 ? (
            <>
              <p className="text-[#cfdad5]">They saw this first, and the release is signed:</p>
              <ul className="list-disc pl-5 text-[#cfdad5]">
                {p.accepted.map((x) => (
                  <li key={x}>{x}</li>
                ))}
              </ul>
            </>
          ) : p.proven ? (
            <p className="text-[#d6ece2]">
              Worked out just now from {p.legs.reduce((a, l) => a + l.readings.length, 0)} signed readings. Nobody typed any of them.
            </p>
          ) : (
            <ul className="mt-1 list-disc pl-5 text-[#ffe1dc]">
              {p.problems.map((x) => (
                <li key={x}>{x}</li>
              ))}
            </ul>
          )}
        </div>
        {b.held && (
          <div className="no-print flex gap-2">
            <Button look="plain" onClick={() => decide(true)}>
              Release
            </Button>
            <Button look="plain" onClick={() => decide(false)}>
              Discard
            </Button>
          </div>
        )}
      </motion.section>
      <h2 className="mb-1 text-xl font-semibold">Where it has been</h2>
      <p className="no-print mb-4 text-soft">
        Point at a chart to read it. Click a reading to change it in the database, the way someone with the password could.
      </p>
      <ol className="space-y-4">
        {p.legs.map((l, i) => (
          <motion.li
            key={`${l.place}-${l.from}`}
            initial={{ opacity: 0, y: 10 }}
            animate={{ opacity: 1, y: 0 }}
            transition={{ delay: Math.min(i, 6) * 0.06 }}
            className="card grid gap-5 p-5 md:grid-cols-[230px_minmax(0,1fr)]"
          >
            <div>
              <h3 className="text-lg font-semibold">{l.name}</h3>
              <p className="text-sm text-soft">
                {when(l.from)}
                <br />
                {l.to ? `${span(l.to - l.from)} there` : `still there, ${span(d.now - l.from)}`}
              </p>
              <p className={`mt-2 text-sm ${l.signed && l.missing <= 10 && l.tooWarm <= 30 ? 'text-ok' : 'text-bad'}`}>
                {!l.signed
                  ? 'A signature does not fit'
                  : l.missing > 10
                    ? `${span(l.missing)} with no reading`
                    : l.warmest === undefined || l.warmest === null
                      ? 'Too short for a reading'
                      : `Warmest ${l.warmest.toFixed(1)} °C`}
              </p>
            </div>
            <TempChart
              readings={l.readings}
              top={l.top}
              from={Math.min(l.from, l.readings[0]?.at ?? l.from)}
              to={l.to ?? d.now}
              label={when}
              onPick={(r) => {
                setTarget({ leg: l, r })
                setValue('')
              }}
            />
          </motion.li>
        ))}
      </ol>
      <Dialog open={target !== null} title="Change a stored reading" onClose={() => setTarget(null)}>
        <form
          onSubmit={(e) => {
            e.preventDefault()
            tamper()
          }}
        >
          <p className="text-soft">
            {target?.leg.name} signed <span className="font-mono text-ink">{target?.r.value.toFixed(1)} °C</span> at{' '}
            {target && when(target.r.at)}. This edits the database directly. It doesn't have the device's key, so it can't sign again.
          </p>
          <label className="mt-4 block text-sm font-medium">
            Make it say
            <input
              value={value}
              onChange={(e) => setValue(e.target.value)}
              inputMode="decimal"
              placeholder="4.0"
              className="field mt-1 block max-w-40 font-mono"
            />
          </label>
          <div className="mt-5 flex justify-end gap-2">
            <Button type="button" look="ghost" onClick={() => setTarget(null)}>
              Cancel
            </Button>
            <Button look="bad" disabled={!value.trim() || Number.isNaN(Number(value))}>
              Change it
            </Button>
          </div>
        </form>
      </Dialog>
    </Page>
  )
}
