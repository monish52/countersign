import { motion } from 'motion/react'
import { Plug, Printer, PrinterX, Unplug } from 'lucide-react'
import type { BoxLive } from '../../api'
import { Button } from '../../ui'

export function BoxStrip({
  live,
  onNetwork,
  onPrinter,
}: {
  live: BoxLive | null
  onNetwork: (on: boolean) => void
  /** Only a test kept on paper prints stickers. */
  onPrinter?: (on: boolean) => void
}) {
  if (!live)
    return (
      <div className="glass px-5 py-3.5 text-[15px] text-[#ffb4a8]">The bench box isn't answering. This strip lights up when it does.</div>
    )
  // A box that can't do its work must never look healthy.
  const wrong = [live.problem, ...live.machines.filter((m) => m.problem).map((m) => `${m.name}: ${m.problem}`)].filter(Boolean)
  // While the box is sending, a record waits for less than a second. That is no news.
  const stuck = live.waiting > 0 && !(live.online && live.connected && !live.problem)
  return (
    <div className="glass flex flex-wrap items-center gap-x-6 gap-y-2 px-5 py-3">
      <span className="flex items-center gap-2.5">
        <span
          className={`size-2.5 rounded-full ${live.online && live.connected && !live.problem ? 'bg-digit' : 'bg-[#ffb38a]'} [animation:pulse-dot_2s_infinite]`}
        />
        <b className="font-medium whitespace-nowrap text-white">{live.boxId}</b>
        <span className="text-digit-dim">
          {!live.online
            ? 'no network, still recording'
            : live.problem
              ? 'not being accepted'
              : live.connected
                ? 'sending live'
                : 'looking for the server'}
        </span>
      </span>
      <span className="text-sm text-digit-dim">
        Last record <span className="digits">#{live.lastSeq}</span>
      </span>
      <span className="text-sm text-digit-dim">
        Waiting to send{' '}
        <motion.span
          key={stuck ? live.waiting : 0}
          initial={stuck ? { scale: 1.5 } : false}
          animate={{ scale: 1 }}
          className={`inline-block ${stuck ? 'font-mono text-[#ffb38a]' : 'digits'}`}
        >
          {live.waiting}
        </motion.span>
      </span>
      <span className="hidden text-sm text-digit-dim 2xl:inline">
        Scale says <span className="digits whitespace-pre">{live.scale.text}</span>
      </span>
      <span className="ml-auto" />
      {live.printer !== undefined && onPrinter && (
        <Button look="glass" onClick={() => onPrinter(!live.printer)}>
          {live.printer ? (
            <>
              <PrinterX size={15} />
              Switch the printer off
            </>
          ) : (
            <>
              <Printer size={15} />
              Printer is off: write by hand
            </>
          )}
        </Button>
      )}
      <Button look="glass" onClick={() => onNetwork(!live.online)}>
        {live.online ? (
          <>
            <Unplug size={15} />
            Pull the network cable
          </>
        ) : (
          <>
            <Plug size={15} />
            Plug it back in
          </>
        )}
      </Button>
      {wrong.length > 0 && (
        <ul role="alert" className="w-full space-y-1 border-t border-glass-line pt-2 text-sm text-[#ffb4a8]">
          {wrong.map((w) => (
            <li key={w}>{w}</li>
          ))}
        </ul>
      )}
    </div>
  )
}
