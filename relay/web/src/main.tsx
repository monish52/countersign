import { QueryClientProvider } from '@tanstack/react-query'
import { Boxes, FileCheck2, FlaskConical, RotateCcw, Scale } from 'lucide-react'
import { motion } from 'motion/react'
import { StrictMode, useState } from 'react'
import { createRoot } from 'react-dom/client'
import { BrowserRouter, Navigate, NavLink, Route, Routes } from 'react-router-dom'
import { call, LabContext, queries, useLiveLab } from './api'
import './index.css'
import Compare from './pages/Compare'
import LabPage from './pages/LabPage'
import Records from './pages/Records'
import Tests from './pages/Tests'
import { Button, Dialog, Toasts, useTry } from './ui'

const places = [
  { to: '/', text: 'Live lab', icon: Boxes },
  { to: '/tests', text: 'Tests', icon: FlaskConical },
  { to: '/records', text: 'Signed records', icon: FileCheck2 },
  { to: '/worth-it', text: 'Is it worth it?', icon: Scale },
]

function App() {
  const { lab, lost } = useLiveLab()
  const attempt = useTry()
  const [resetting, setResetting] = useState(false),
    [asking, setAsking] = useState(false)
  const reset = async () => {
    setResetting(true)
    await attempt(() => call('/reset', {}), 'The lab is back to 09:00.')
    queries.invalidateQueries()
    setResetting(false)
    setAsking(false)
  }
  return (
    <div className="min-h-dvh">
      <header className="sticky top-0 z-30 flex flex-wrap items-center gap-x-8 gap-y-1 border-b border-line bg-[#f3f6f4] px-4 py-2.5 sm:px-6">
        <NavLink to="/" className="flex items-center gap-2.5 font-display text-[19px] font-semibold tracking-tight">
          <img src="/favicon.svg" width="28" height="28" alt="" />
          Relay
        </NavLink>
        <nav className="flex gap-1 max-lg:order-last max-lg:w-full">
          {places.map((p) => (
            <NavLink
              key={p.to}
              to={p.to}
              end={p.to === '/'}
              className={({ isActive }) =>
                `relative flex min-h-9 items-center gap-2 rounded-[10px] px-3 text-[15px] whitespace-nowrap max-sm:min-h-10 max-sm:px-2 max-sm:text-sm ${isActive ? 'font-medium text-ink' : 'text-soft hover:text-ink'}`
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
                  <p.icon size={16} className="relative max-sm:hidden" />
                  <span className="relative">{p.text}</span>
                </>
              )}
            </NavLink>
          ))}
        </nav>
        <button
          onClick={() => setAsking(true)}
          disabled={resetting}
          className="ml-auto flex min-h-9 items-center gap-2 rounded-[10px] max-sm:min-h-10 px-3 text-sm text-soft hover:bg-ink/6 hover:text-ink"
        >
          <RotateCcw size={15} className={resetting ? 'animate-spin' : ''} />
          Start the day again
        </button>
      </header>
      <Dialog open={asking} title="Start the day again?" onClose={() => setAsking(false)}>
        <p className="text-soft">
          This deletes every order, every signed record and every test you built in the practice lab. It can't be undone.
        </p>
        <div className="mt-5 flex justify-end gap-2">
          <Button data-first type="button" look="ghost" onClick={() => setAsking(false)}>
            Cancel
          </Button>
          <Button look="bad" busy={resetting} onClick={reset}>
            Delete and start again
          </Button>
        </div>
      </Dialog>
      {lab?.notSaving && !lost && (
        <p role="alert" className="fixed inset-x-0 bottom-0 z-40 bg-bad-bg px-6 py-2 text-center text-sm text-[#8f1d17]">
          The lab is running, but its records can't be saved right now. They are kept in memory and tried again every second.
        </p>
      )}
      {lost && (
        <p role="alert" className="fixed inset-x-0 bottom-0 z-40 bg-warn-bg px-6 py-2 text-center text-sm text-[#5d4310]">
          The server has stopped answering. The lab is saved and carries on when it comes back.
        </p>
      )}
      {!lab ? (
        <div className="grid min-h-[70vh] place-items-center text-soft">Opening the lab</div>
      ) : (
        <LabContext.Provider value={lab}>
          <Routes>
            <Route index element={<LabPage />} />
            <Route path="tests" element={<Tests />} />
            <Route path="records" element={<Records />} />
            <Route path="worth-it" element={<Compare />} />
            <Route path="*" element={<Navigate to="/" replace />} />
          </Routes>
        </LabContext.Provider>
      )}
      <p className="pb-6 text-center text-[13px] text-faint">Practice lab. The robot, the machines and the tubes are made up.</p>
    </div>
  )
}

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <QueryClientProvider client={queries}>
      <Toasts>
        <BrowserRouter>
          <App />
        </BrowserRouter>
      </Toasts>
    </QueryClientProvider>
  </StrictMode>,
)
