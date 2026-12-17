import { AlertTriangle, Check, CircleDashed, Clock3, Eye, FlaskConical, Loader2, OctagonAlert, ShieldCheck, X } from 'lucide-react'
import { AnimatePresence, motion } from 'motion/react'
import {
  Component,
  createContext,
  useCallback,
  useContext,
  useEffect,
  useRef,
  useState,
  type ButtonHTMLAttributes,
  type ReactNode,
} from 'react'
import { Link } from 'react-router-dom'
import { type Box, type BoxEvent, clockSec, type Finding, num, queries, type Status, type StickerFace, usePeople, usePicture } from './api'

const looks = {
  main: 'bg-pen text-white hover:bg-pen-deep disabled:bg-[#8b97c4]',
  plain: 'bg-white text-ink border border-[#b4beb9] hover:border-ink disabled:text-faint disabled:border-line',
  bad: 'bg-bad text-white hover:bg-[#8f1d17] disabled:bg-[#cf9a96]',
  ghost: 'text-soft hover:bg-ink/6 hover:text-ink disabled:opacity-50',
  glass: 'bg-glass-2 text-[#e6eeea] border border-glass-line hover:border-digit-dim disabled:opacity-45',
}
const shape =
  'inline-flex min-h-9 max-sm:min-h-10 items-center justify-center gap-2 rounded-[9px] px-3.5 py-1.5 text-sm font-medium whitespace-nowrap transition-[background,border-color,transform] duration-150 active:translate-y-px'

/** Goes somewhere. A button does something. */
export const LinkButton = ({ to, look = 'main', children }: { to: string; look?: keyof typeof looks; children: ReactNode }) => (
  <Link to={to} className={`${shape} ${looks[look]}`}>
    {children}
  </Link>
)

export function Button({
  look = 'main',
  busy,
  children,
  className = '',
  ...rest
}: ButtonHTMLAttributes<HTMLButtonElement> & { look?: keyof typeof looks; busy?: boolean }) {
  return (
    <button {...rest} disabled={rest.disabled || busy} className={`${shape} ${looks[look]} ${className}`}>
      {busy && <Loader2 size={15} className="animate-spin" />}
      {children}
    </button>
  )
}

const statuses: Record<Status, { text: string; cls: string; icon: ReactNode }> = {
  waiting: { text: 'Not started', cls: 'bg-ink/7 text-soft', icon: <CircleDashed size={13} /> },
  testing: { text: 'On the bench', cls: 'bg-[#dfe6fa] text-pen-deep', icon: <FlaskConical size={13} /> },
  confirm: { text: 'Check the reading', cls: 'bg-warn-bg text-warn', icon: <Eye size={13} /> },
  review: { text: 'Problem to decide', cls: 'bg-bad-bg text-bad', icon: <OctagonAlert size={13} /> },
  ready: { text: 'Ready to sign', cls: 'bg-[#dfe6fa] text-pen-deep', icon: <Clock3 size={13} /> },
  approved: { text: 'Approved', cls: 'bg-ok-bg text-ok', icon: <ShieldCheck size={13} /> },
  rejected: { text: 'Rejected', cls: 'bg-ink text-white', icon: <X size={13} /> },
}
const Pill = ({ cls, icon, children }: { cls: string; icon?: ReactNode; children: ReactNode }) => (
  <span className={`inline-flex items-center gap-1.5 rounded-full px-2.5 py-0.5 text-[13px] font-medium whitespace-nowrap ${cls}`}>
    {icon}
    {children}
  </span>
)
export const StatusPill = ({ status }: { status: Status }) => (
  <Pill cls={statuses[status].cls} icon={statuses[status].icon}>
    {statuses[status].text}
  </Pill>
)
export const statusText = (s: Status) => statuses[s].text
export function SeverityPill({ severity }: { severity: Finding['severity'] }) {
  const s = {
    critical: ['bg-bad text-white', 'Critical', <OctagonAlert size={13} key="i" />],
    major: ['bg-bad-bg text-bad', 'Major', <AlertTriangle size={13} key="i" />],
    minor: ['bg-warn-bg text-warn', 'Minor', <Eye size={13} key="i" />],
  }[severity] as [string, string, ReactNode]
  return (
    <Pill cls={s[0]} icon={s[2]}>
      {s[1]}
    </Pill>
  )
}
export const needsText = {
  paper: 'The sheet shows it',
  both: "Only the machine's record shows it",
  device: 'Found by checking the signature',
}

export const Page = ({
  title,
  lead,
  actions,
  children,
}: {
  title: ReactNode
  lead?: ReactNode
  actions?: ReactNode
  children: ReactNode
}) => (
  <main className="mx-auto w-full max-w-[1280px] px-8 pt-8 pb-20 max-sm:px-4 max-sm:pt-6">
    <header className="mb-6 flex flex-wrap items-end justify-between gap-4">
      <div>
        <h1 className="text-[30px] leading-tight font-semibold">{title}</h1>
        {lead && <p className="mt-1 max-w-[68ch] text-soft">{lead}</p>}
      </div>
      {actions && <div className="no-print flex flex-wrap gap-2">{actions}</div>}
    </header>
    {children}
  </main>
)
/** Still loading, or it failed. A page that only spins hides the reason. */
export const Loading = ({ error }: { error?: Error | null }) =>
  error ? (
    <div role="alert" className="grid min-h-[50vh] place-items-center px-6 text-center">
      <div>
        <p className="font-display text-lg font-semibold">This page couldn't be loaded</p>
        <p className="mt-1 text-soft">{error.message}</p>
        <Button look="plain" className="mt-4" onClick={() => queries.refetchQueries({ type: 'active' })}>
          Try again
        </Button>
      </div>
    </div>
  ) : (
    <div role="status" className="grid min-h-[50vh] place-content-center justify-items-center gap-3 px-6 text-center text-faint">
      <span className="late">
        <Loader2 className="animate-spin" aria-label="Loading" />
      </span>
      <p className="late [animation-delay:3s]">Waking the server up. The first visit takes about 15 seconds.</p>
    </div>
  )
export const Empty = ({ title, children }: { title: string; children?: ReactNode }) => (
  <div className="card grid place-items-center px-6 py-14 text-center">
    <p className="font-display text-lg font-semibold">{title}</p>
    {children && <div className="mt-1 max-w-[52ch] text-soft">{children}</div>}
  </div>
)

/** The device's side of the story: dark glass, green digits. */
export function Readout({
  event,
  decimals = 2,
  compact,
  children,
}: {
  event: BoxEvent
  decimals?: number
  compact?: boolean
  children?: ReactNode
}) {
  return (
    <div className={`glass ${compact ? 'px-3 py-2' : 'px-4 py-3'}`}>
      {event.photoSha && <PlatePhoto sha={event.photoSha} spots={event.spots} className="mb-2.5 max-w-[210px]" />}
      <div className="flex items-baseline justify-between gap-3">
        <span className={`digits ${compact ? 'text-lg' : 'text-[26px] leading-none'}`}>
          {event.type === 'scan' ? 'SCANNED' : num(event.value, decimals) || 'PHOTO'}
          <span className="ml-1.5 text-sm text-digit-dim">{event.type === 'scan' ? '' : event.unit}</span>
        </span>
        <span className="font-mono text-[13px] text-digit-dim">{clockSec(event.at)}</span>
      </div>
      {children}
      <p className="mt-2 flex items-center gap-1.5 text-[13px] text-digit-dim">
        <ShieldCheck size={13} /> {event.boxId} record {event.seq}, signed
      </p>
    </div>
  )
}

export function PlatePhoto({ sha, spots, className = '' }: { sha: string; spots?: Box[]; className?: string }) {
  const url = usePicture(`/photos/${sha}`)
  return (
    <div className={`relative aspect-square overflow-hidden rounded-lg bg-black/40 ${className}`}>
      {url && <img src={url} alt="Photo of the germ-test plate" className="size-full object-cover" />}
      {spots?.map((s, i) => (
        <motion.span
          key={i}
          initial={{ opacity: 0, scale: 2 }}
          animate={{ opacity: 1, scale: 1 }}
          transition={{ delay: 0.25 + i * 0.03, duration: 0.2 }}
          className="absolute rounded-full border-2 border-bad"
          style={{ left: `${s.x * 100}%`, top: `${s.y * 100}%`, width: `${s.w * 100}%`, height: `${s.h * 100}%` }}
        />
      ))}
    </div>
  )
}

/** The sticker exactly as the printer makes it, square code included. */
export function StickerPicture({ face, className = '' }: { face: StickerFace; className?: string }) {
  const url = usePicture(
    `/stickers/draw?${new URLSearchParams(
      Object.entries(face)
        .filter(([k]) => k !== 'signedBy')
        .map(([k, v]) => [k, String(v)]),
    )}`,
  )
  return (
    <span className={`block aspect-[560/92] bg-white ${className}`}>
      {url && (
        <img
          src={url}
          draggable={false}
          alt={`Sticker ${face.no}: ${face.reading}${face.print > 1 ? `, print ${face.print}` : ''}`}
          className="block w-full select-none"
        />
      )}
    </span>
  )
}

/** Cuts one entry out of the sheet picture, so people see the handwriting and not our copy of it. */
export function SheetCrop({ url, box, height = 46, className = '' }: { url?: string; box?: Box; height?: number; className?: string }) {
  const [shape, setShape] = useState(1) // width of the whole sheet picture divided by its height
  if (!url || !box) return null
  const full = height / box.h // how tall the whole sheet would be at this zoom
  return (
    <div className={`relative overflow-hidden ${className}`} style={{ height, width: box.w * full * shape, maxWidth: '100%' }}>
      <img
        src={url}
        alt=""
        onLoad={(e) => setShape(e.currentTarget.naturalWidth / e.currentTarget.naturalHeight)}
        className="absolute max-w-none"
        style={{ height: full, width: full * shape, left: -box.x * full * shape, top: -box.y * full }}
      />
    </div>
  )
}

export function Dialog({ open, title, onClose, children }: { open: boolean; title: string; onClose: () => void; children: ReactNode }) {
  const ref = useRef<HTMLDialogElement>(null)
  useEffect(() => {
    const d = ref.current
    if (open && d && !d.open) {
      d.showModal()
      ;(d.querySelector<HTMLElement>('[data-first]') ?? d.querySelector<HTMLElement>('input, select, textarea'))?.focus()
    }
    if (!open && d?.open) d.close()
  }, [open])
  return (
    <dialog
      ref={ref}
      onClose={onClose}
      onMouseDown={(e) => e.target === ref.current && onClose()} // not onClick: selecting text and letting go outside would close it
      className="m-auto w-[min(520px,92vw)] rounded-2xl bg-card p-0 text-ink shadow-[0_30px_80px_-20px_rgb(22_35_31/.5)] backdrop:bg-ink/45"
    >
      {open && (
        <div className="p-6">
          <div className="mb-4 flex items-start justify-between gap-4">
            <h2 className="text-xl font-semibold">{title}</h2>
            <button onClick={onClose} aria-label="Close" className="-m-1.5 rounded-lg p-1.5 text-soft hover:bg-ink/7">
              <X size={18} />
            </button>
          </div>
          {children}
        </div>
      )}
    </dialog>
  )
}

type Signing = {
  needNote?: boolean
  noteLabel?: string
  start?: string
  yes: string
  look?: 'main' | 'bad'
  onSign: (note: string, pin: string) => Promise<unknown>
  onClose: () => void
}

/** Signing always asks for the PIN again, even when someone is already signed in. */
export const SignDialog = ({ open, title, ...form }: Signing & { open: boolean; title: string }) => (
  <Dialog open={open} title={title} onClose={form.onClose}>
    <SignForm {...form} />
  </Dialog>
)

/** Made new each time the dialog opens, so a PIN or a note never carries over to the next signature. */
function SignForm({ needNote, noteLabel = 'Reason', start = '', yes, look = 'main', onSign, onClose }: Signing) {
  const practice = usePeople()?.practice
  const [note, setNote] = useState(start),
    [pin, setPin] = useState(''),
    [error, setError] = useState(''),
    [busy, setBusy] = useState(false)
  const submit = async (e: { preventDefault: () => void }) => {
    e.preventDefault()
    setBusy(true)
    setError('')
    try {
      await onSign(note, pin)
      onClose()
    } catch (x) {
      setError((x as Error).message)
    } finally {
      setBusy(false)
    }
  }
  return (
    <form onSubmit={submit} className="space-y-4">
      <label className="block text-sm font-medium">
        {noteLabel}
        {!needNote && <span className="font-normal text-faint"> (optional)</span>}
        <textarea value={note} onChange={(e) => setNote(e.target.value)} rows={4} className="field mt-1 font-normal" />
      </label>
      <label className="block text-sm font-medium">
        Your PIN
        <input
          data-first
          type="password"
          inputMode="numeric"
          autoComplete="off"
          value={pin}
          onChange={(e) => setPin(e.target.value)}
          className="field mt-1 block max-w-40 font-mono tracking-[.3em]"
          autoFocus
        />
        {practice && <span className="mt-1 block font-normal text-faint">Practice PIN: 1234</span>}
      </label>
      {error && (
        <p role="alert" className="rounded-lg bg-bad-bg px-3 py-2 text-sm text-bad">
          {error}
        </p>
      )}
      <div className="flex justify-end gap-2">
        <Button type="button" look="ghost" onClick={onClose}>
          Cancel
        </Button>
        <Button look={look} busy={busy} disabled={!pin || (needNote && !note.trim())}>
          {yes}
        </Button>
      </div>
    </form>
  )
}

type Toast = { id: number; text: string; bad?: boolean }
const ToastContext = createContext<(text: string, bad?: boolean) => void>(() => {})
export const useToast = () => useContext(ToastContext)
export function Toasts({ children }: { children: ReactNode }) {
  const [list, setList] = useState<Toast[]>([])
  const say = useCallback((text: string, bad?: boolean) => {
    const id = Date.now() + Math.random()
    setList((l) => [...l.slice(-2), { id, text, bad }])
    setTimeout(() => setList((l) => l.filter((t) => t.id !== id)), bad ? 7000 : 4000)
  }, [])
  return (
    <ToastContext.Provider value={say}>
      {children}
      <div
        role="status"
        className="no-print pointer-events-none fixed bottom-6 left-1/2 z-50 flex -translate-x-1/2 flex-col items-center gap-2"
      >
        <AnimatePresence>
          {list.map((t) => (
            <motion.div
              key={t.id}
              layout
              initial={{ opacity: 0, y: 16 }}
              animate={{ opacity: 1, y: 0 }}
              exit={{ opacity: 0, scale: 0.96 }}
              className={`flex max-w-[92vw] items-center gap-2 rounded-xl px-4 py-2.5 text-sm font-medium text-white shadow-lg ${t.bad ? 'bg-bad' : 'bg-ink'}`}
            >
              {t.bad ? <AlertTriangle size={16} /> : <Check size={16} className="text-digit" />}
              {t.text}
            </motion.div>
          ))}
        </AnimatePresence>
      </div>
    </ToastContext.Provider>
  )
}

/** Catches a fault while drawing a page, so one broken page doesn't leave a white screen. */
export class Fault extends Component<{ children: ReactNode }, { error: Error | null }> {
  state = { error: null as Error | null }
  static getDerivedStateFromError(error: Error) {
    return { error }
  }
  render() {
    if (!this.state.error) return this.props.children
    return (
      <div role="alert" className="grid min-h-dvh place-items-center px-6 text-center">
        <div>
          <p className="font-display text-xl font-semibold">This page stopped working</p>
          <p className="mt-1 text-soft">Everything signed or sent is safe. Go back, and try once more.</p>
          <Button className="mt-4" onClick={() => location.assign('/')}>
            Back to the overview
          </Button>
        </div>
      </div>
    )
  }
}
