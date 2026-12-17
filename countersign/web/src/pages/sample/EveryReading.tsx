import { FileText } from 'lucide-react'
import { useQuery } from '@tanstack/react-query'
import { useState } from 'react'
import { type BoxEvent, clock, dayKey, getBlob, num, refOf, type SampleFull, usePicture, when } from '../../api'
import { decimalsFor, show } from '../../readings'
import { Dialog, Loading, PlatePhoto } from '../../ui'

/** How a reading reached us, in the words people see. */
const cameHow = (e: BoxEvent) => (e.type === 'photo' || e.type === 'display' ? 'Read from a photo' : 'From the machine')

const Tag = ({ look, children }: { look: 'ok' | 'bad' | 'warn' | 'plain'; children: string }) => (
  <span
    className={`inline-block rounded-full px-2.5 py-0.5 text-[13px] font-medium whitespace-nowrap ${{ ok: 'bg-ok-bg text-ok', bad: 'bg-bad-bg text-bad', warn: 'bg-warn-bg text-warn', plain: 'bg-ink/8 text-soft' }[look]}`}
  >
    {children}
  </span>
)

/** Every reading of a test, used or not, in the order it happened. Nothing is hidden, so the officer sees what the analyst saw. */
export function EveryReading({ d, step, flagged }: { d: SampleFull; step?: string; flagged?: Set<string> }) {
  const [open, setOpen] = useState<BoxEvent | null>(null)
  const used = new Set(d.direct!.used)
  const typed = d.direct!.typed.filter((t) => !step || t.step === step)
  const lines = [
    ...d.events.filter((e) => !step || e.step === step).map((e) => ({ at: e.at, seq: e.seq, e, t: null })),
    ...typed.map((t) => ({ at: t.typedAt, seq: 0, e: null, t })),
  ].sort((a, b) => a.at - b.at || a.seq - b.seq)
  // The day is shown once, and again only when it changes: a plate's journey takes several.
  const label = (key?: string) => d.method.steps.find((s) => s.key === key)?.label ?? 'Fits no step'
  if (!lines.length) return <p className="px-5 py-8 text-center text-soft">No machine has sent anything for this test.</p>
  return (
    <>
      <ul className="divide-y divide-line">
        {lines.map(({ at, e, t }, i) => {
          const newDay = i === 0 || dayKey(at) !== dayKey(lines[i - 1].at)
          const why = e && d.direct!.notUsed.find((n) => n.boxId === e.boxId && n.seq === e.seq)
          const isScan = e?.type === 'scan' || e?.type === 'plate_label'
          const counts = e && used.has(refOf(e))
          // Only the last number typed for a step can count, and only while no machine gave one.
          const superseded =
            t &&
            (d.direct!.used.some((r) => d.events.some((x) => refOf(x) === r && x.step === t.step)) ||
              d.direct!.typed.findLast((x) => x.step === t.step) !== t)
          const late = e && d.direct!.late.includes(refOf(e))
          return (
            <li key={e ? refOf(e) : `typed-${at}`} data-guide={!isScan && !t && !why && !counts && !late ? 'left-out' : undefined}>
              {newDay && <p className="bg-bench px-5 py-1.5 text-[13px] font-medium text-soft">{when(at).replace(/ \d\d:\d\d$/, '')}</p>}
              <div
                className={`flex flex-wrap items-center gap-x-5 gap-y-1.5 px-5 py-3.5 ${e && flagged?.has(refOf(e)) ? 'bg-bad-bg/50' : ''}`}
              >
                <span className="w-12 shrink-0 font-mono text-sm text-soft">{clock(at)}</span>
                <span className="min-w-40 flex-1">
                  <span className="block text-sm text-soft">{label(e?.step ?? t?.step)}</span>
                  <span className={`${isScan ? '' : 'font-mono'} text-[17px] ${why ? 'text-soft line-through' : ''}`}>
                    {t
                      ? `${num(t.value, decimalsFor(d, t.step))} ${d.method.steps.find((s) => s.key === t.step)?.unit ?? ''}`
                      : isScan
                        ? e!.type === 'scan'
                          ? e!.unit
                            ? `Scanned at ${e!.unit}`
                            : 'Scanned'
                          : 'Label printed'
                        : show(d, e!)}
                  </span>
                  {why && (
                    <span className="block text-sm text-soft">
                      {why.setBy}: {why.reason}
                    </span>
                  )}
                </span>
                {e?.photoSha && e.type === 'photo' && (
                  <button onClick={() => setOpen(e)} aria-label="See the photo" className="rounded-lg hover:opacity-85">
                    <PlatePhoto sha={e.photoSha} spots={e.spots} className="size-16" />
                  </button>
                )}
                {e?.photoSha && e.type !== 'photo' && (
                  <button onClick={() => setOpen(e)} className="flex min-h-10 items-center gap-1.5 text-sm text-pen hover:underline">
                    <FileText size={14} />
                    {e.type === 'display' ? 'See the photo' : 'See the file'}
                  </button>
                )}
                <span className="flex flex-wrap gap-1.5">
                  {!isScan && (t ? <Tag look="warn">Typed by hand</Tag> : <Tag look="plain">{cameHow(e!)}</Tag>)}
                  {!isScan &&
                    (late ? (
                      <Tag look="bad">Came after signing</Tag>
                    ) : why || (t && superseded) ? (
                      <Tag look="warn">Not used</Tag>
                    ) : counts || t ? (
                      <Tag look="ok">Used</Tag>
                    ) : (
                      <Tag look="bad">No reason given</Tag>
                    ))}
                </span>
              </div>
            </li>
          )
        })}
      </ul>
      <Dialog
        open={open !== null}
        title={open?.type === 'photo' || open?.type === 'display' ? 'The photo' : 'The file, as the machine saved it'}
        onClose={() => setOpen(null)}
      >
        {open && <Kept e={open} />}
      </Dialog>
    </>
  )
}

function Kept({ e }: { e: BoxEvent }) {
  if (e.type === 'photo') return <PlatePhoto sha={e.photoSha!} spots={e.spots} className="mx-auto max-w-[460px]" />
  return e.type === 'display' ? <Photo sha={e.photoSha!} /> : <Text sha={e.photoSha!} />
}

function Photo({ sha }: { sha: string }) {
  const url = usePicture(`/photos/${sha}`)
  return url ? <img src={url} alt="The machine's display" className="w-full rounded-lg" /> : <Loading />
}

function Text({ sha }: { sha: string }) {
  const { data } = useQuery({ queryKey: ['file', sha], queryFn: async () => (await getBlob(`/photos/${sha}`)).text() })
  return <pre className="overflow-x-auto rounded-lg bg-glass p-4 font-mono text-sm text-digit">{data ?? 'Loading'}</pre>
}
