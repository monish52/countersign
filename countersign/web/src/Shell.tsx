import {
  BookOpenCheck,
  ChevronsUpDown,
  FileText,
  FlaskConical,
  HardDrive,
  LayoutDashboard,
  LogOut,
  PlayCircle,
  RotateCcw,
  ScanSearch,
  TestTubes,
} from 'lucide-react'
import { motion } from 'motion/react'
import { Fragment, useEffect, useRef, useState } from 'react'
import { NavLink, Outlet, useNavigate } from 'react-router-dom'
import { type Overview, type Person, send, signIn, signOut, useGet, useLive, useMe, usePeople } from './api'
import Guide from './Guide'
import { useToast } from './ui'

const places = [
  { to: '/', text: 'Overview', icon: LayoutDashboard, end: true },
  { to: '/bench', text: 'Bench', icon: FlaskConical },
  { to: '/samples', text: 'Samples', icon: TestTubes },
  { to: '/review', text: 'Problems', icon: ScanSearch },
  { to: '/boxes', text: 'Bench boxes', icon: HardDrive, first: 'Proof' },
  { to: '/audit', text: 'Audit trail', icon: BookOpenCheck },
  { to: '/report', text: 'Site report', icon: FileText },
]

export const Mark = ({ size = 30 }: { size?: number }) => <img src="/favicon.svg" width={size} height={size} alt="" />

export default function Shell() {
  useLive()
  const me = useMe(),
    practice = usePeople()?.practice
  const open = useGet<Overview>('/overview').data?.open ?? 0
  const [guide, setGuide] = useState(() => sessionStorage.getItem('guide') === 'on')
  const showGuide = (on: boolean) => {
    setGuide(on)
    sessionStorage.setItem('guide', on ? 'on' : 'off')
  }

  return (
    <div className="grid min-h-dvh grid-cols-[224px_1fr] max-lg:grid-cols-[68px_1fr] print:block">
      <aside className="no-print sticky top-0 flex h-dvh flex-col border-r border-line bg-[#f3f6f4] px-3 py-5">
        <NavLink to="/" className="mb-7 flex items-center gap-2.5 px-2 font-display text-[19px] font-semibold tracking-tight">
          <Mark />
          <span className="max-lg:hidden">Countersign</span>
        </NavLink>
        <nav className="flex flex-col gap-0.5">
          {places.map((p) => (
            <Fragment key={p.to}>
              {p.first && <p className="mt-5 mb-1 px-3 text-[13px] text-faint max-lg:invisible">{p.first}</p>}
              <NavLink
                to={p.to}
                end={p.end}
                title={p.text}
                className={({ isActive }) =>
                  `relative flex min-h-10 items-center gap-3 rounded-[10px] px-3 text-[15px] transition-colors ${isActive ? 'font-medium text-ink' : 'text-soft hover:bg-ink/5 hover:text-ink'}`
                }
              >
                {({ isActive }) => (
                  <>
                    {isActive && (
                      <motion.span
                        layoutId="here"
                        transition={{ type: 'spring', stiffness: 520, damping: 42 }}
                        className="absolute inset-0 rounded-[10px] border border-line bg-white"
                      />
                    )}
                    <p.icon size={18} className="relative shrink-0" />
                    <span className="relative max-lg:hidden">{p.text}</span>
                    {p.to === '/review' && open > 0 && (
                      <span className="relative ml-auto rounded-full bg-bad px-2 text-[13px] font-medium text-white max-lg:absolute max-lg:top-0.5 max-lg:right-0.5 max-lg:px-1.5 max-lg:text-[11px]">
                        {open}
                      </span>
                    )}
                  </>
                )}
              </NavLink>
            </Fragment>
          ))}
        </nav>
        <div className="mt-auto space-y-2">
          <button
            onClick={() => showGuide(!guide)}
            title="Guided demo"
            className="flex min-h-10 w-full items-center gap-3 rounded-[10px] px-3 text-[15px] text-soft hover:bg-ink/5 hover:text-ink"
          >
            <PlayCircle size={18} className="shrink-0" />
            <span className="max-lg:hidden">{guide ? 'Hide the guide' : 'Guided demo'}</span>
          </button>
          {me && <PersonMenu me={me} />}
        </div>
      </aside>
      <div className="min-w-0">
        <Outlet />
        {practice && (
          <p className="no-print px-8 pb-6 text-center text-[13px] text-faint">
            Practice lab. All people, batches and readings are made up.
          </p>
        )}
      </div>
      {guide && <Guide onClose={() => showGuide(false)} />}
    </div>
  )
}

export const Face = ({ name }: { name: string }) => (
  <span className="grid size-8 shrink-0 place-items-center rounded-full bg-ink text-[13px] font-medium text-white">
    {name
      .split(' ')
      .map((x) => x[0])
      .join('')}
  </span>
)

/** In the practice lab one person plays every role, so switching is one click. */
function PersonMenu({ me }: { me: Person }) {
  const [open, setOpen] = useState(false)
  const lab = usePeople(),
    people = lab?.practice ? lab.people : []
  const ref = useRef<HTMLDivElement>(null)
  const go = useNavigate()
  const say = useToast()
  const [resetting, setResetting] = useState(false)
  useEffect(() => {
    if (!open) return
    const away = (e: Event) => {
      if (e instanceof KeyboardEvent ? e.key === 'Escape' : !ref.current?.contains(e.target as Node)) setOpen(false)
    }
    addEventListener('pointerdown', away)
    addEventListener('keydown', away)
    return () => {
      removeEventListener('pointerdown', away)
      removeEventListener('keydown', away)
    }
  }, [open])
  const become = async (p: Person) => {
    try {
      await signIn(p.id, '1234')
      setOpen(false)
      say(`You are now ${p.name}, ${p.title.toLowerCase()}.`)
    } catch (e) {
      say((e as Error).message, true)
    }
  }
  const reset = async () => {
    setResetting(true)
    try {
      await send('POST', '/practice/reset')
      await signIn('farah', '1234')
      go('/')
      say('The practice lab is back to the start.')
    } catch (e) {
      say((e as Error).message, true)
    } finally {
      setResetting(false)
      setOpen(false)
    }
  }
  return (
    <div ref={ref} className="relative">
      {open && (
        <motion.div
          initial={{ opacity: 0, y: 6 }}
          animate={{ opacity: 1, y: 0 }}
          className="absolute bottom-full left-0 z-30 mb-2 w-64 rounded-xl border border-line bg-white p-1.5 shadow-[0_18px_50px_-18px_rgb(22_35_31/.45)]"
        >
          {lab?.practice && <p className="px-2.5 pt-1.5 pb-1 text-[13px] text-faint">Practice lab: switch person</p>}
          {people.map((p) => (
            <button
              key={p.id}
              onClick={() => become(p)}
              className={`flex w-full items-center gap-2.5 rounded-lg px-2.5 py-1.5 text-left hover:bg-bench ${p.id === me.id ? 'bg-bench' : ''}`}
            >
              <Face name={p.name} />
              <span className="leading-tight">
                <span className="block text-sm font-medium">{p.name}</span>
                <span className="text-[13px] text-faint">{p.title}</span>
              </span>
            </button>
          ))}
          {lab?.practice && <hr className="my-1.5 border-line" />}
          {lab?.practice && (
            <button
              onClick={reset}
              disabled={resetting}
              className="flex w-full items-center gap-2.5 rounded-lg px-3 py-2 text-left text-sm hover:bg-bench"
            >
              <RotateCcw size={15} className={resetting ? 'animate-spin' : ''} />
              {resetting ? 'Setting up again. On a free host this takes a few minutes.' : 'Start the practice lab again'}
            </button>
          )}
          <button onClick={signOut} className="flex w-full items-center gap-2.5 rounded-lg px-3 py-2 text-left text-sm hover:bg-bench">
            <LogOut size={15} />
            Sign out
          </button>
        </motion.div>
      )}
      <button
        onClick={() => setOpen(!open)}
        aria-expanded={open}
        className="flex w-full items-center gap-2.5 rounded-[10px] border border-line bg-white p-2 text-left max-lg:justify-center max-lg:border-0 max-lg:bg-transparent max-lg:p-1"
      >
        <Face name={me.name} />
        <span className="min-w-0 leading-tight max-lg:hidden">
          <span className="block truncate text-sm font-medium">{me.name}</span>
          <span className="text-[13px] text-faint">{me.title}</span>
        </span>
        <ChevronsUpDown size={15} className="ml-auto text-faint max-lg:hidden" />
      </button>
    </div>
  )
}
