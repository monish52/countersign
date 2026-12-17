import { AlertTriangle, Check, Loader2, X } from 'lucide-react'
import { AnimatePresence, motion } from 'motion/react'
import { createContext, useCallback, useContext, useEffect, useRef, useState, type ButtonHTMLAttributes, type ReactNode } from 'react'

const looks = {
  main: 'bg-pen text-white hover:bg-pen-deep disabled:bg-[#8b97c4]',
  plain: 'bg-white text-ink border border-[#b4beb9] hover:border-ink disabled:text-faint disabled:border-line',
  bad: 'bg-bad text-white hover:bg-[#8f1d17] disabled:bg-[#cf9a96]',
  ghost: 'text-soft hover:bg-ink/6 hover:text-ink disabled:opacity-50',
}
export function Button({
  look = 'main',
  busy,
  children,
  className = '',
  ...rest
}: ButtonHTMLAttributes<HTMLButtonElement> & { look?: keyof typeof looks; busy?: boolean }) {
  return (
    <button
      {...rest}
      onClick={(e) => e.detail < 2 && rest.onClick?.(e)} // a double click does the thing once
      disabled={rest.disabled || busy}
      className={`inline-flex min-h-9 items-center justify-center gap-2 rounded-[9px] max-sm:min-h-10 px-3.5 py-1.5 text-sm font-medium whitespace-nowrap transition-[background,border-color,transform] duration-150 active:translate-y-px ${looks[look]} ${className}`}
    >
      {busy && <Loader2 size={15} className="animate-spin" />}
      {children}
    </button>
  )
}

export const Page = ({ title, lead, actions, children }: { title: string; lead?: ReactNode; actions?: ReactNode; children: ReactNode }) => (
  <main className="mx-auto w-full max-w-[1280px] px-4 pt-8 pb-16 sm:px-8">
    <header className="mb-6 flex flex-wrap items-end justify-between gap-4">
      <div>
        <h1 className="text-[30px] leading-tight font-semibold">{title}</h1>
        {lead && <p className="mt-1 max-w-[68ch] text-soft">{lead}</p>}
      </div>
      {actions && <div className="flex flex-wrap gap-2">{actions}</div>}
    </header>
    {children}
  </main>
)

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
      onClick={(e) => e.target === ref.current && onClose()}
      className="m-auto w-[min(560px,92vw)] rounded-2xl bg-card p-0 text-ink shadow-[0_30px_80px_-20px_rgb(22_35_31/.5)] backdrop:bg-ink/45"
    >
      {open && (
        <div className="p-6">
          <div className="mb-4 flex items-start justify-between gap-4">
            <h2 className="text-xl font-semibold">{title}</h2>
            <button
              onClick={onClose}
              aria-label="Close"
              className="-m-1.5 grid size-9 place-items-center rounded-lg text-soft max-sm:size-10 hover:bg-ink/7"
            >
              <X size={18} />
            </button>
          </div>
          {children}
        </div>
      )}
    </dialog>
  )
}

type Toast = { id: number; text: string; bad?: boolean }
const ToastContext = createContext<(text: string, bad?: boolean) => void>(() => {})
export const useToast = () => useContext(ToastContext)

/** Runs something and shows the server's own words if it refuses. */
export function useTry() {
  const say = useToast()
  return useCallback(
    async (f: () => Promise<unknown>, ok?: string) => {
      try {
        await f()
        if (ok) say(ok)
        return true
      } catch (e) {
        say((e as Error).message, true)
        return false
      }
    },
    [say],
  )
}

export function Toasts({ children }: { children: ReactNode }) {
  const [list, setList] = useState<Toast[]>([])
  const say = useCallback((text: string, bad?: boolean) => {
    const id = Date.now() + Math.random()
    setList((l) => [...l.slice(-2), { id, text, bad }])
    setTimeout(() => setList((l) => l.filter((t) => t.id !== id)), bad ? 7000 : 3500)
  }, [])
  return (
    <ToastContext.Provider value={say}>
      {children}
      <div role="status" className="pointer-events-none fixed bottom-12 left-1/2 z-50 flex -translate-x-1/2 flex-col items-center gap-2">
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
