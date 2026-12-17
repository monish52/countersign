import { QueryClientProvider } from '@tanstack/react-query'
import { ArrowLeft, ArrowRight, Map, PackageOpen, PlayCircle, RotateCcw, Scale, ShieldCheck, X } from 'lucide-react'
import { motion, MotionConfig } from 'motion/react'
import { StrictMode, useLayoutEffect, useState } from 'react'
import { createRoot } from 'react-dom/client'
import { BrowserRouter, Navigate, NavLink, Route, Routes, useLocation, useNavigate, useNavigationType } from 'react-router-dom'
import { call, NetworkContext, queries, useLiveNetwork } from './api'
import './index.css'
import BagPage from './pages/BagPage'
import Live from './pages/Live'
import Proof from './pages/Proof'
import Stock from './pages/Stock'
import Worth from './pages/Worth'
import { Button, Dialog, Toasts, useTry } from './ui'

const places = [
  { to: '/', text: 'Live network', icon: Map },
  { to: '/stock', text: 'Shelves', icon: PackageOpen },
  { to: '/proof', text: 'Proof of cold', icon: ShieldCheck },
  { to: '/worth-it', text: 'Is it worth it?', icon: Scale },
]

function App() {
  const { network, lost } = useLiveNetwork()
  const attempt = useTry(),
    go = useNavigate()
  const [resetting, setResetting] = useState(false),
    [asking, setAsking] = useState(false),
    [guide, setGuide] = useState(() => sessionStorage.getItem('guide') === 'on')
  const showGuide = (on: boolean) => {
    setGuide(on)
    sessionStorage.setItem('guide', on ? 'on' : 'off')
  }
  const { pathname } = useLocation(),
    how = useNavigationType()
  useLayoutEffect(() => {
    if (how !== 'POP') scrollTo(0, 0) // a new page starts at its top, and going back keeps its place
  }, [pathname, how])
  const reset = async () => {
    setResetting(true)
    go('/')
    await attempt(() => call('/reset', {}), 'The network is back to its first morning.')
    queries.clear()
    setResetting(false)
    setAsking(false)
  }
  return (
    <div className="min-h-dvh">
      <header className="no-print z-30 flex flex-wrap items-center gap-x-8 gap-y-1 border-b border-line bg-[#f3f6f4] px-6 py-2.5 lg:sticky lg:top-0">
        <NavLink to="/" className="flex items-center gap-2.5 font-display text-[19px] font-semibold tracking-tight">
          <img src="/favicon.svg" width="28" height="28" alt="" />
          Coldpass
        </NavLink>
        <nav className="flex gap-1 max-sm:-mx-3 max-sm:grid max-sm:w-[calc(100%+24px)] max-sm:grid-cols-2">
          {places.map((p) => (
            <NavLink
              key={p.to}
              to={p.to}
              end={p.to === '/'}
              className={({ isActive }) =>
                `relative flex min-h-9 items-center gap-2 rounded-[10px] px-3 text-[15px] max-sm:min-h-10 ${isActive ? 'font-medium text-ink' : 'text-soft hover:text-ink'}`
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
                  <p.icon size={16} className="relative" />
                  <span className="relative">{p.text}</span>
                </>
              )}
            </NavLink>
          ))}
        </nav>
        <div className="ml-auto flex gap-1 max-sm:-mx-3">
          <button
            onClick={() => showGuide(!guide)}
            className="flex min-h-9 items-center gap-2 rounded-[10px] px-3 text-sm text-soft max-sm:min-h-10 hover:bg-ink/6 hover:text-ink"
          >
            <PlayCircle size={16} />
            {guide ? 'Hide the guide' : 'Guided demo'}
          </button>
          <button
            onClick={() => setAsking(true)}
            disabled={resetting}
            className="flex min-h-9 items-center gap-2 rounded-[10px] px-3 text-sm text-soft max-sm:min-h-10 hover:bg-ink/6 hover:text-ink"
          >
            <RotateCcw size={15} className={resetting ? 'animate-spin' : ''} />
            {resetting ? 'Setting up' : 'Start again'}
          </button>
        </div>
      </header>
      <Dialog open={asking} title="Start the network again?" onClose={() => setAsking(false)}>
        <p className="text-soft">
          This deletes every bag, trip and signed record in the practice network and goes back to the first morning. It can't be undone.
        </p>
        <div className="mt-5 flex justify-end gap-2">
          <Button type="button" look="ghost" onClick={() => setAsking(false)}>
            Cancel
          </Button>
          <Button data-first look="bad" busy={resetting} onClick={reset}>
            Delete and start again
          </Button>
        </div>
      </Dialog>
      {network?.notSaving && !lost && (
        <p role="alert" className="bg-bad-bg px-6 py-2 text-center text-sm text-[#8f1d17]">
          The network is running, but its records can't be saved right now. They are kept in memory and tried again every second.
        </p>
      )}
      {lost && (
        <p
          role="alert"
          className="fixed inset-x-0 bottom-0 z-30 border-t border-[#e5cf94] bg-warn-bg px-6 py-2 text-center text-sm text-[#5d4310]"
        >
          The server has stopped answering, so this page is standing still. Everything is saved, and it carries on by itself when the server
          is back.
        </p>
      )}
      {!network ? (
        <div className="grid min-h-[70vh] place-items-center text-soft">Opening the network</div>
      ) : (
        <NetworkContext.Provider value={network}>
          <Routes>
            <Route index element={<Live />} />
            <Route path="stock" element={<Stock />} />
            <Route path="bags/:id" element={<BagPage />} />
            <Route path="proof" element={<Proof />} />
            <Route path="worth-it" element={<Worth />} />
            <Route path="*" element={<Navigate to="/" replace />} />
          </Routes>
        </NetworkContext.Provider>
      )}
      <p className="no-print pb-6 text-center text-[13px] text-faint">
        Practice network. The city, the hospitals, the bags and the boxes are made up. Not for medical use.
      </p>
      {guide && <Guide onClose={() => showGuide(false)} />}
    </div>
  )
}

const steps = [
  {
    title: 'Five sites, one shelf',
    text: 'Blood expires in one hospital while another runs out. This morning the five sites started sharing their stock.',
    to: '/',
  },
  {
    title: 'The planner asks first',
    text: 'It shows the chance each bag is used if it stays, and if it moves. Approve one and watch the box leave.',
    to: '/',
  },
  {
    title: 'Try to spoil it',
    text: 'Click a moving box. Open the lid, or unplug the sensor. Then see what happens when it arrives.',
    to: '/',
  },
  { title: 'One bag, two endings', text: 'This is where hardware and software need each other. Send a bag back both ways.', to: '/proof' },
  {
    title: 'An emergency',
    text: 'Press the red button. The network finds bags that suit the patient and sends boxes from the nearest sites.',
    to: '/',
  },
  {
    title: 'Is it worth it?',
    text: 'Four ways of working on the same months, with the weak points written next to the result.',
    to: '/worth-it',
  },
]
function Guide({ onClose }: { onClose: () => void }) {
  const [at, setAt] = useState(() => Number(sessionStorage.getItem('guide-step') ?? 0))
  const go = useNavigate()
  const move = (i: number) => {
    setAt(i)
    sessionStorage.setItem('guide-step', String(i))
    go(steps[i].to)
  }
  const arrow = 'grid size-9 place-items-center rounded-[9px] border border-glass-line hover:border-digit-dim disabled:opacity-40'
  return (
    <motion.section
      aria-label="Guided demo"
      drag
      dragMomentum={false}
      initial={{ opacity: 0, y: 20 }}
      animate={{ opacity: 1, y: 0 }}
      className="no-print glass fixed bottom-6 left-6 z-40 w-[340px] cursor-grab p-4 shadow-[0_24px_60px_-18px_rgb(22_35_31/.6)] active:cursor-grabbing"
    >
      <div className="flex items-start justify-between gap-3">
        <h2 className="text-lg font-semibold text-white">{steps[at].title}</h2>
        <button onClick={onClose} aria-label="Close the guide" className="-m-1 rounded-md p-1 text-digit-dim hover:text-white">
          <X size={17} />
        </button>
      </div>
      <p className="mt-1 text-[15px] text-[#cfdad5]">{steps[at].text}</p>
      <div className="mt-4 flex items-center gap-2">
        <div className="mr-auto flex gap-1.5">
          {steps.map((_, i) => (
            <button
              key={i}
              aria-label={`Go to step ${i + 1}`}
              onClick={() => move(i)}
              className={`h-2 rounded-full transition-all ${i === at ? 'w-5 bg-digit' : 'w-2 bg-glass-line hover:bg-digit-dim'}`}
            />
          ))}
        </div>
        <button aria-label="Back" className={arrow} disabled={at === 0} onClick={() => move(at - 1)}>
          <ArrowLeft size={15} />
        </button>
        <button aria-label="Next" className={arrow} disabled={at === steps.length - 1} onClick={() => move(at + 1)}>
          <ArrowRight size={15} />
        </button>
      </div>
    </motion.section>
  )
}

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <QueryClientProvider client={queries}>
      <MotionConfig reducedMotion="user">
        <Toasts>
          <BrowserRouter>
            <App />
          </BrowserRouter>
        </Toasts>
      </MotionConfig>
    </QueryClientProvider>
  </StrictMode>,
)
