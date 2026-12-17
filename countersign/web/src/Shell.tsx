import {
  BookOpenCheck,
  ChevronsUpDown,
  FileText,
  FlaskConical,
  HardDrive,
  LayoutDashboard,
  Loader2,
  LogOut,
  PlayCircle,
  RotateCcw,
  ScanSearch,
  TestTubes,
} from 'lucide-react'
import { motion } from 'motion/react'
import { Fragment, useEffect, useLayoutEffect, useRef, useState } from 'react'
import { NavLink, Outlet, useLocation, useNavigate, useNavigationType } from 'react-router-dom'
import { type Overview, type Person, signIn, signOut, startAgain, useGet, useLive, useMe, usePeople } from './api'
import Guide from './Guide'
import { useToast } from './ui'

const places = [
  { to: '/', text: 'Overview', icon: LayoutDashboard, end: true },
  { to: '/bench', text: 'Bench', icon: FlaskConical },
  { to: '/samples', text: 'Tests', icon: TestTubes },
  { to: '/review', text: 'Problems', icon: ScanSearch },
  { to: '/boxes', text: 'Machines', icon: HardDrive, first: 'Proof' },
  { to: '/audit', text: 'Audit trail', icon: BookOpenCheck },
  { to: '/report', text: 'Site report', icon: FileText },
]

/** One line of the menu. On a small screen the name goes under its picture. */
const item =
  'relative flex min-h-10 items-center gap-3 rounded-[10px] px-3 text-[15px] max-lg:min-h-11 max-lg:flex-col max-lg:justify-center max-lg:gap-0.5 max-lg:px-0 max-lg:text-[11px] max-lg:leading-tight'

export const Mark = ({ size = 30 }: { size?: number }) => <img src="/favicon.svg" width={size} height={size} alt="" />

/** A new page starts at its top, and the browser tab says which page it is. Going back keeps the place the person had. */
function useArrival() {
  const { pathname } = useLocation()
  const how = useNavigationType()
  const last = useRef(pathname)
  useLayoutEffect(() => {
    if (last.current !== pathname && how !== 'POP') scrollTo(0, 0)
    last.current = pathname
    const [, area, id] = pathname.split('/')
    const place = places.find((p) => p.to === `/${area}`)?.text
    document.title = (place ? [id, place, 'Countersign'].filter(Boolean) : ['Page not found', 'Countersign']).join(' · ')
  }, [pathname, how])
}

export default function Shell() {
  const down = useLive()
  useArrival()
  const guideButton = useRef<HTMLButtonElement>(null)
  const me = useMe(),
    practice = usePeople()?.practice
  const open = useGet<Overview>('/overview').data?.open ?? 0
  const [guide, setGuide] = useState(() => sessionStorage.getItem('guide') === 'on')
  const [tour, setTour] = useState(0) // a fresh lab begins the tour again
  const showGuide = (on: boolean) => {
    setGuide(on)
    sessionStorage.setItem('guide', on ? 'on' : 'off')
    if (!on) guideButton.current?.focus()
  }
  // Somebody who has never opened the guide sees where to begin.
  const newHere = !guide && sessionStorage.getItem('guide') === null

  return (
    <div className="grid min-h-dvh grid-cols-[224px_1fr] max-lg:grid-cols-[68px_1fr] print:block">
      <aside className="no-print sticky top-0 flex h-dvh flex-col border-r border-line bg-[#f3f6f4] px-3 py-5 max-lg:px-1 max-lg:py-3">
        <NavLink
          to="/"
          aria-label="Countersign, to the overview"
          className="mb-7 flex items-center gap-2.5 px-2 font-display text-[19px] font-semibold tracking-tight max-lg:mb-3 max-lg:justify-center"
        >
          <Mark />
          <span className="max-lg:hidden">Countersign</span>
        </NavLink>
        <nav className="flex flex-col gap-0.5">
          {places.map((p) => (
            <Fragment key={p.to}>
              {p.first && <p className="mt-5 mb-1 px-3 text-[13px] text-faint max-lg:hidden">{p.first}</p>}
              <NavLink
                to={p.to}
                end={p.end}
                className={({ isActive }) =>
                  `${item} transition-colors ${isActive ? 'font-medium text-ink' : 'text-soft hover:bg-ink/5 hover:text-ink'}`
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
                    <span className="relative">{p.text}</span>
                    {p.to === '/review' && open > 0 && (
                      <span className="relative ml-auto rounded-full bg-bad px-2 text-[13px] font-medium text-white max-lg:absolute max-lg:top-0 max-lg:right-1.5 max-lg:px-1.5 max-lg:text-[11px]">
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
            ref={guideButton}
            onClick={() => showGuide(!guide)}
            className={`${item} w-full text-left max-lg:text-center ${newHere ? 'bg-pen font-medium text-white hover:bg-pen-deep' : 'text-soft hover:bg-ink/5 hover:text-ink'}`}
          >
            <PlayCircle size={18} className="shrink-0" />
            <span>{guide ? 'Hide the guide' : 'Guided demo'}</span>
          </button>
          <div className="min-h-[54px] max-lg:min-h-10">
            {me && (
              <PersonMenu
                me={me}
                onFresh={() => {
                  sessionStorage.removeItem('guide-step')
                  setTour((n) => n + 1)
                }}
              />
            )}
          </div>
        </div>
      </aside>
      <div className="min-w-0">
        <Outlet />
        {practice && (
          <p className="no-print px-8 pb-6 text-center max-sm:px-4 text-[13px] text-faint">
            Practice lab. All people, batches and readings are made up.
          </p>
        )}
      </div>
      {guide && <Guide key={tour} onClose={() => showGuide(false)} />}
      {down && (
        <p
          role="status"
          className="late no-print fixed top-3 left-1/2 z-50 flex w-max max-w-[92vw] -translate-x-1/2 items-center gap-2 rounded-xl bg-warn-bg px-4 py-2.5 text-sm font-medium text-warn shadow-lg [animation-delay:2s]"
        >
          <Loader2 size={16} className="shrink-0 animate-spin" />
          The server isn't answering. Trying again, usually for about 15 seconds.
        </p>
      )}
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
function PersonMenu({ me, onFresh }: { me: Person; onFresh: () => void }) {
  const [open, setOpen] = useState(false)
  const lab = usePeople(),
    people = lab?.practice ? lab.people : []
  const ref = useRef<HTMLDivElement>(null)
  const go = useNavigate()
  const say = useToast()
  const [resetting, setResetting] = useState(false)
  const [next, setNext] = useState('') // who is being signed in
  const [sure, setSure] = useState(false) // clearing everybody's work takes a second press
  const close = () => {
    setOpen(false)
    setSure(false)
    ref.current?.querySelector<HTMLElement>('[aria-expanded]')?.focus()
  }
  useEffect(() => {
    if (!open || resetting) return
    const away = (e: Event) => {
      if (!(e instanceof KeyboardEvent)) {
        if (!ref.current?.contains(e.target as Node)) setOpen(false)
      } else if (e.key === 'Escape') close()
    }
    addEventListener('pointerdown', away)
    addEventListener('keydown', away)
    return () => {
      removeEventListener('pointerdown', away)
      removeEventListener('keydown', away)
    }
  }, [open, resetting])
  const become = async (p: Person) => {
    if (p.id === me.id) return close()
    setNext(p.id)
    try {
      await signIn(p.id, '1234')
      close()
      say(`You are now ${p.name}, ${p.title.toLowerCase()}.`)
    } catch (e) {
      say((e as Error).message, true)
    } finally {
      setNext('')
    }
  }
  const reset = async () => {
    setSure(false)
    setResetting(true)
    try {
      await startAgain()
      onFresh()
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
              disabled={resetting || next !== ''}
              aria-current={p.id === me.id}
              className={`flex w-full items-center gap-2.5 rounded-lg px-2.5 py-1.5 text-left hover:bg-bench ${p.id === me.id ? 'bg-bench' : ''}`}
            >
              <Face name={p.name} />
              <span className="leading-tight">
                <span className="block text-sm font-medium">{p.name}</span>
                <span className="text-[13px] text-faint">{p.title}</span>
              </span>
              {next === p.id && <Loader2 size={16} className="ml-auto animate-spin" />}
            </button>
          ))}
          {lab?.practice && <hr className="my-1.5 border-line" />}
          {lab?.practice && (
            <button
              onClick={() => (sure ? reset() : setSure(true))}
              disabled={resetting}
              className="flex w-full items-center gap-2.5 rounded-lg px-3 py-2 text-left text-sm hover:bg-bench"
            >
              <RotateCcw size={15} className={resetting ? 'animate-spin' : ''} />
              {resetting
                ? 'Setting up again. On a free host this takes a few minutes.'
                : sure
                  ? 'This clears what everybody did. Press again to go on.'
                  : 'Start the practice lab again'}
            </button>
          )}
          <button
            onClick={signOut}
            disabled={resetting}
            className="flex w-full items-center gap-2.5 rounded-lg px-3 py-2 text-left text-sm hover:bg-bench"
          >
            <LogOut size={15} />
            Sign out
          </button>
        </motion.div>
      )}
      <button
        onClick={() => setOpen(resetting || !open)}
        aria-expanded={open}
        aria-label={`${me.name}, ${me.title}. Switch person or sign out`}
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
