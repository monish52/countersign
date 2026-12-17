import { Printer, Tag, X } from 'lucide-react'
import { motion } from 'motion/react'
import { useRef } from 'react'
import type { Sticker, StickerFace } from '../../api'
import { StickerPicture } from '../../ui'

/** What has come out of the sticker printer for this sample, newest first. */
export function Printed({ stickers }: { stickers: Sticker[] }) {
  if (stickers.length === 0) return null
  return (
    <li className="overflow-hidden rounded-xl border border-line bg-card p-3">
      <p className="mb-2 flex items-center gap-1.5 text-sm font-medium">
        <Printer size={14} />
        {stickers.length === 1 ? 'Sticker printed' : `${stickers.length} stickers printed`}
      </p>
      <div className="space-y-1.5">
        {[...stickers].reverse().map((s) => (
          <motion.div key={s.id} layout initial={{ y: -34, opacity: 0 }} animate={{ y: 0, opacity: 1 }} transition={{ duration: 0.45 }}>
            <StickerPicture face={s.face} />
          </motion.div>
        ))}
      </div>
    </li>
  )
}

/** A sticker in a row of the sheet, with the analyst's signature running across its edge onto the paper. */
export const OnSheet = ({
  face,
  signature,
  onSign,
  onPeel,
}: {
  face: StickerFace
  signature: string | null
  onSign: () => void
  onPeel: () => void
}) => (
  <motion.span
    initial={{ scale: 1.12, opacity: 0 }}
    animate={{ scale: 1, opacity: 1, rotate: -0.5 }}
    transition={{ duration: 0.2 }}
    className="relative block w-full max-w-[380px] shadow-[0_2px_5px_rgb(22_35_31/.22)]"
  >
    <StickerPicture face={face} />
    <button
      onClick={onSign}
      aria-pressed={signature !== null}
      title={signature ? 'Signed across the edge. Click to remove' : 'Sign across the edge'}
      className={`absolute top-1/2 left-full -translate-x-1/2 -translate-y-1/2 -rotate-[7deg] font-hand text-[17px] whitespace-nowrap text-pen ${signature ? '' : 'rounded-md border border-dashed border-pen/60 bg-paper px-2 text-[14px]'}`}
    >
      {signature ?? 'Sign here'}
    </button>
    <button
      onClick={onPeel}
      aria-label={`Peel off sticker ${face.no}`}
      title="Peel it off"
      className="absolute -top-2.5 -left-2.5 grid size-6 place-items-center rounded-full border border-[#b4beb9] bg-white text-soft hover:border-bad hover:text-bad"
    >
      <X size={13} />
    </button>
  </motion.span>
)

/** Stickers that are printed but not on the sheet. The box knows about every one of them. */
export function Loose({ stickers, onStick }: { stickers: Sticker[]; onStick: (s: Sticker, row?: string) => void }) {
  const dragged = useRef(false) // letting go after a drag also counts as a click, which would send it to its own row
  return (
    <section className="card p-5">
      <h2 className="flex items-center gap-2 text-lg font-semibold">
        <Tag size={17} />
        Stickers not on the sheet
      </h2>
      <p className="text-sm text-soft">The box knows it printed these. Click one to stick it in its row, or drag it to any row.</p>
      <div className="mt-3 space-y-2 empty:mt-0">
        {stickers.map((s) => (
          <motion.button
            key={s.id}
            layout
            drag
            dragSnapToOrigin
            dragMomentum={false}
            whileDrag={{ scale: 1.05, zIndex: 30 }}
            onPointerDown={() => {
              dragged.current = false
            }}
            onDragStart={() => {
              dragged.current = true
            }}
            onClick={() => {
              if (!dragged.current) onStick(s)
            }}
            onDragEnd={(_, i) => {
              const row = document
                .elementsFromPoint(i.point.x - scrollX, i.point.y - scrollY)
                .map((x) => x.closest<HTMLElement>('[data-row]')?.dataset.row)
                .find(Boolean)
              if (row) onStick(s, row)
            }}
            className="relative block w-full cursor-grab shadow-[0_2px_6px_rgb(22_35_31/.25)] active:cursor-grabbing"
          >
            <StickerPicture face={s.face} />
          </motion.button>
        ))}
      </div>
    </section>
  )
}
