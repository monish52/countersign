import { Camera, Video, VideoOff } from 'lucide-react'
import { AnimatePresence, motion } from 'motion/react'
import { useEffect, useRef, useState } from 'react'
import { type Step, onDay } from '../../api'
import { Button, useToast } from '../../ui'
import { type Act, Slider, Station } from './parts'

function spots(n: number, start: number) {
  const list: { x: number; y: number; r: number }[] = []
  let seed = start
  const r = () => (seed = (seed * 16807) % 2147483647) / 2147483647
  for (let i = 0; list.length < n && i < 4000; i++) {
    const a = r() * 6.283,
      d = Math.sqrt(r()) * 80,
      p = { x: 100 + Math.cos(a) * d, y: 100 + Math.sin(a) * d, r: 2.4 + r() * 3 }
    if (list.every((q) => Math.hypot(q.x - p.x, q.y - p.y) > q.r + p.r + 2)) list.push(p)
  }
  return list
}

/** Draws the plate on screen into a picture, so the photo shows exactly the plate people were looking at. */
async function shootPlate(svg: SVGSVGElement) {
  const copy = svg.cloneNode(true) as SVGSVGElement
  copy.setAttribute('xmlns', 'http://www.w3.org/2000/svg')
  copy.setAttribute('width', '820')
  copy.setAttribute('height', '820')
  // The dots grow in on screen. The photo always shows them at full size.
  copy.querySelectorAll('circle[data-r]').forEach((c) => {
    c.setAttribute('r', c.getAttribute('data-r')!)
    c.removeAttribute('style')
  })
  const img = new Image()
  img.src = `data:image/svg+xml;utf8,${encodeURIComponent(new XMLSerializer().serializeToString(copy))}`
  await img.decode()
  const c = document.createElement('canvas')
  c.width = 900
  c.height = 900
  const g = c.getContext('2d')!
  g.fillStyle = '#232a2c'
  g.fillRect(0, 0, 900, 900)
  g.drawImage(img, 40, 12, 820, 820)
  return c.toDataURL('image/jpeg', 0.92)
}

export function PlateCam({
  id,
  step,
  act,
  onCounted,
  next,
  warmFrom,
  minHours = 0,
}: {
  id: string
  step: Step
  act: Act
  onCounted: (n: number) => void
  next: () => void
  /** When the plate went into the incubator, and how long it has to stay. */
  warmFrom?: number
  minHours?: number
}) {
  const [n, setN] = useState(6),
    [flash, setFlash] = useState(0),
    [real, setReal] = useState(false),
    [busy, setBusy] = useState(false)
  const video = useRef<HTMLVideoElement>(null),
    plate = useRef<SVGSVGElement>(null)
  const [seed] = useState(() => 1 + Math.floor(Math.random() * 1e6))
  const say = useToast()
  const [opened] = useState(() => Date.now())
  const ready = warmFrom ? warmFrom + minHours * 3_600_000 : undefined
  useEffect(() => {
    if (!real) return
    let stream: MediaStream | undefined,
      gone = false
    navigator.mediaDevices
      ?.getUserMedia({ video: { width: 1280 } })
      .then((s) => {
        if (gone) {
          s.getTracks().forEach((t) => t.stop())
          return
        }
        stream = s
        if (video.current) video.current.srcObject = s
      })
      .catch(() => {
        say("This computer's camera can't be used here.", true)
        setReal(false)
      })
    return () => {
      gone = true
      stream?.getTracks().forEach((t) => t.stop())
    }
  }, [real, say])
  const picture = async () => {
    const v = video.current
    if (!real || !v) return plate.current ? shootPlate(plate.current) : undefined
    const c = document.createElement('canvas')
    c.width = v.videoWidth
    c.height = v.videoHeight
    c.getContext('2d')!.drawImage(v, 0, 0)
    return c.toDataURL('image/jpeg', 0.85)
  }
  const shoot = async () => {
    setBusy(true)
    setFlash((f) => f + 1)
    try {
      if (await act('photo', { sampleId: id, step: step.key, image: await picture() })) {
        onCounted(n)
        setTimeout(next, 500)
      }
    } catch {
      say('The photo could not be taken. Try again.', true)
    } finally {
      setBusy(false)
    }
  }
  return (
    <Station
      title={step.label}
      help={
        ready && opened < ready ? (
          <span className="text-warn">
            This plate needs {minHours} hours of warmth. It is ready {onDay(ready)}. A photo before then will be marked as too soon.
          </span>
        ) : (
          'Choose how much grew. The box stamps the photo with its own clock and signs it, so a swapped photo would show.'
        )
      }
      controls={
        <>
          {!real && <Slider label="Spots on the plate" min={0} max={40} step={1} value={n} onChange={setN} show={String(n)} />}
          <Button look="plain" onClick={() => setReal(!real)}>
            {real ? <VideoOff size={15} /> : <Video size={15} />}
            {real ? 'Use the practice plate' : 'Use my camera'}
          </Button>
          <Button onClick={shoot} busy={busy}>
            <Camera size={15} />
            Take the photo
          </Button>
        </>
      }
    >
      <div className="relative w-full max-w-[290px] overflow-hidden rounded-xl bg-[#232a2c] p-3">
        {real ? (
          <video ref={video} autoPlay muted playsInline className="aspect-square w-full rounded-lg object-cover" />
        ) : (
          <svg ref={plate} viewBox="0 0 200 200" role="img" aria-label={`A plate with ${n} spots`}>
            <circle cx="100" cy="100" r="97" fill="#c4cbc6" />
            <circle cx="100" cy="100" r="91" fill="#ddc181" />
            {spots(n, seed).map((p, i) => (
              <motion.circle
                key={i}
                data-r={p.r}
                cx={p.x}
                cy={p.y}
                initial={{ r: 0 }}
                animate={{ r: p.r }}
                fill="#f7f4e8"
                stroke="#9c7e45"
                strokeOpacity=".5"
              />
            ))}
          </svg>
        )}
        <AnimatePresence>
          {flash > 0 && (
            <motion.span
              key={flash}
              initial={{ opacity: 0.95 }}
              animate={{ opacity: 0 }}
              transition={{ duration: 0.55 }}
              className="pointer-events-none absolute inset-0 bg-white"
            />
          )}
        </AnimatePresence>
      </div>
    </Station>
  )
}
