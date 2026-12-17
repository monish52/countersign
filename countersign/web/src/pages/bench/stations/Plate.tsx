import { motion } from 'motion/react'
import { Printer, ScanLine } from 'lucide-react'
import { useState } from 'react'
import { Button } from '../../../ui'
import { Station, type StationProps } from '../parts'

const Dish = ({ code }: { code: string }) => (
  <div className="relative grid size-[150px] shrink-0 place-items-center sm:size-[170px] rounded-full border-4 border-[#c4cbc6] bg-[#ddc181] shadow-[0_22px_40px_-20px_rgb(22_35_31/.5)]">
    <span className="rounded bg-white px-2.5 py-1 font-mono text-[15px]">{code}</span>
  </div>
)

/** The box prints the plate's number, so from this moment the plate is expected back. */
export function PlateLabel({ id, step, act, product }: StationProps & { product: string }) {
  const [busy, setBusy] = useState(false)
  const print = async () => {
    setBusy(true)
    await act('plate-label', { sampleId: id, step: step.key })
    setBusy(false)
  }
  return (
    <Station
      title={step.label}
      help={step.help}
      controls={
        <Button onClick={print} busy={busy}>
          <Printer size={15} />
          Print the label
        </Button>
      }
    >
      <div className="text-center">
        <Dish code={busy ? 'Printing' : id} />
        <p className="mt-4 text-soft">For {product.toLowerCase()}</p>
      </div>
    </Station>
  )
}

/** Two codes scanned together: the plate, and the place it is in. */
export function PlateScan({ id, step, act, product }: StationProps & { product: string }) {
  const [busy, setBusy] = useState(false)
  const inRoom = step.key === 'collect'
  const place = inRoom ? `ROOM-${product.match(/\d+/)?.[0] ?? '1'}` : 'INCUBATOR-1'
  const scan = async () => {
    setBusy(true)
    await new Promise((r) => setTimeout(r, 700))
    await act('scan', { sampleId: id, step: step.key, place })
    setBusy(false)
  }
  return (
    <Station
      title={step.label}
      help={step.help}
      controls={
        <Button onClick={scan} busy={busy}>
          <ScanLine size={15} />
          Scan both codes
        </Button>
      }
    >
      <div className="flex flex-wrap items-center justify-center gap-8">
        <Dish code={id} />
        <div className="relative overflow-hidden rounded-lg border border-line bg-white px-6 py-8 text-center">
          <span className="block text-sm text-soft">{inRoom ? 'Code on the door' : 'Code on the incubator'}</span>
          <span className="mt-1 block font-mono text-xl font-medium">{place}</span>
          {busy && (
            <motion.span
              initial={{ top: '0%' }}
              animate={{ top: '100%' }}
              transition={{ duration: 0.7 }}
              className="absolute inset-x-0 h-1 bg-[#ff3b30] shadow-[0_0_14px_3px_rgb(255_59_48/.7)]"
            />
          )}
        </div>
      </div>
    </Station>
  )
}
