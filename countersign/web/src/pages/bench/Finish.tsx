import { ArrowRight, Check } from 'lucide-react'
import { useState } from 'react'
import { type BoxEvent, num, queries, refOf, type SampleFull, send, useMe, usePeople } from '../../api'
import { Button, LinkButton, PlatePhoto } from '../../ui'
import { HandOver } from '../../HandOver'
import { show } from '../../readings'
import { WhyNot } from './Readings'

const readingTypes = ['weight', 'weight_unsaved', 'value', 'run', 'file', 'display', 'photo']

/** Every step has a reading. The analyst looks at the result, explains anything left out, and signs. */
export function Finish({ d, onDoNotUse }: { d: SampleFull; onDoNotUse: (e: BoxEvent, reason: string) => Promise<boolean> }) {
  const practice = usePeople()?.practice
  const [pin, setPin] = useState(''),
    [busy, setBusy] = useState(false),
    [error, setError] = useState(''),
    [asking, setAsking] = useState<BoxEvent | null>(null)
  const { result, passes, used, notUsed, typed } = d.direct!
  const unexplained = d.events.filter(
    (e) => readingTypes.includes(e.type) && !used.includes(refOf(e)) && !notUsed.some((n) => n.boxId === e.boxId && n.seq === e.seq),
  )
  // The count is the one number here that a picture can settle, so the picture is shown before the signature.
  const plate = d.events.find((e) => e.type === 'photo' && e.photoSha && used.includes(refOf(e)))
  const sign = async (e: { preventDefault: () => void }) => {
    e.preventDefault()
    setBusy(true)
    setError('')
    try {
      await send('POST', `/samples/${d.sample.id}/finish`, { code: pin, seen: d.events.length })
      await queries.invalidateQueries()
    } catch (x) {
      setError((x as Error).message)
    } finally {
      setBusy(false)
    }
  }
  return (
    <section className="card overflow-hidden">
      <div className="border-b border-line p-6">
        <h2 className="text-xl font-semibold">Check the result and sign</h2>
        <p className="mt-4 flex flex-wrap items-baseline gap-x-3 gap-y-1">
          <span className="font-display text-5xl font-semibold tracking-tight" data-result>
            {num(result, d.method.fields.find((f) => f.key === d.method.resultField)!.decimals)}
          </span>
          {result !== undefined && result !== null && (
            <span className="text-xl text-soft">{result === 1 ? d.method.resultUnit.replace(/^spots/, 'spot') : d.method.resultUnit}</span>
          )}
          {result === undefined || result === null ? (
            <span className="text-bad">The result can't be worked out. Look for a zero, or a machine set to another unit.</span>
          ) : (
            <span className={`rounded-full px-3 py-1 text-sm font-medium ${passes ? 'bg-ok-bg text-ok' : 'bg-bad-bg text-bad'}`}>
              {passes ? 'Within the limit' : 'Outside the limit'}
            </span>
          )}
        </p>
        <p className="mt-1 text-soft">
          The limit is {d.method.limit}.{d.method.formula && ` Worked out as ${d.method.formula}.`}
        </p>
      </div>
      {plate && (
        <div className="flex flex-wrap items-center gap-5 border-b border-line p-6">
          <PlatePhoto sha={plate.photoSha!} spots={plate.spots} className="w-44 shrink-0" />
          <p className="max-w-[40ch] text-soft">
            The camera counted <b className="font-medium text-ink">{show(d, plate)}</b>, each one circled. If that is wrong, choose the step
            in the list and take the photo again.
          </p>
        </div>
      )}
      {unexplained.length > 0 && (
        <div className="border-b border-line bg-bad-bg px-6 py-4">
          <p className="font-medium text-bad">
            {unexplained.length === 1
              ? 'One reading was left out, and you gave no reason.'
              : `${unexplained.length} readings were left out, and you gave no reason.`}
          </p>
          <ul className="mt-2 space-y-1.5">
            {unexplained.map((e) => (
              <li key={refOf(e)} className="flex items-center gap-4">
                <span className="font-mono">{show(d, e)}</span>
                <button onClick={() => setAsking(e)} className="text-sm font-medium text-pen hover:underline max-sm:min-h-10">
                  Give a reason
                </button>
              </li>
            ))}
          </ul>
        </div>
      )}
      {typed.length > 0 && (
        <p className="border-b border-line bg-warn-bg px-6 py-3 text-warn">
          {typed.length === 1 ? 'One number was' : `${typed.length} numbers were`} typed by hand. The officer will be asked to check.
        </p>
      )}
      <form onSubmit={sign} className="flex flex-wrap items-end gap-4 p-6">
        <label className="text-sm font-medium">
          Your PIN
          <input
            type="password"
            inputMode="numeric"
            autoComplete="off"
            value={pin}
            onChange={(e) => setPin(e.target.value)}
            className="field mt-1 block w-40 font-mono tracking-[.3em]"
          />
        </label>
        <Button busy={busy} disabled={!pin} className="min-h-11 px-6">
          Sign and send
          <ArrowRight size={16} />
        </Button>
        {practice && <span className="pb-2.5 text-sm text-soft">Practice PIN: 1234</span>}
        {error && (
          <p role="alert" className="w-full text-sm text-bad">
            {error}
          </p>
        )}
        <p className="w-full text-sm text-soft">
          After you sign, nothing in this test can be changed. To repeat a step first, choose it in the list.
        </p>
      </form>
      <WhyNot reading={asking} text={asking ? show(d, asking) : ''} onClose={() => setAsking(null)} onSay={onDoNotUse} />
    </section>
  )
}

export const Sent = ({ d }: { d: SampleFull }) => (
  <section className="card grid min-h-[340px] place-items-center p-8 text-center">
    <div>
      <span className="mx-auto grid size-12 place-items-center rounded-full bg-ok text-white">
        <Check size={24} />
      </span>
      <h2 className="mt-4 text-2xl font-semibold">Sent to the quality officer</h2>
      <p className="mx-auto mt-1 mb-5 max-w-[46ch] text-soft">
        {d.sample.finishedBy} signed this test.{' '}
        {d.findings.some((f) => f.status === 'open') ? 'There is something to decide first.' : 'Nothing in it needs explaining.'}
      </p>
      <div className="flex justify-center">
        <LinkButton to={`/samples/${d.sample.id}`}>See what the officer sees</LinkButton>
      </div>
      {useMe()?.role !== 'quality' && <HandOver className="mt-6 text-left">a quality officer approves or rejects this test.</HandOver>}
    </div>
  </section>
)
