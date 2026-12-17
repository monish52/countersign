import { Camera } from 'lucide-react'
import { useEffect, useRef, useState } from 'react'
import { Button, useToast } from '../../../ui'
import { Slider, Station, type StationProps } from '../parts'

/** Draws the meter the way a camera on a stand would see it. The same picture is shown and sent. */
async function draw(c: HTMLCanvasElement, number: string, unit: string) {
  await document.fonts.load("130px 'IBM Plex Mono'")
  const g = c.getContext('2d')!
  const box = (x: number, y: number, w: number, h: number, r: number, fill: string) => {
    g.fillStyle = fill
    g.beginPath()
    g.roundRect(x, y, w, h, r)
    g.fill()
  }
  g.fillStyle = '#b9c1bc'
  g.fillRect(0, 0, 900, 520)
  box(70, 60, 760, 400, 34, '#e9edea')
  box(120, 110, 660, 230, 16, '#14201c')
  g.textBaseline = 'alphabetic'
  g.fillStyle = '#a8f05e'
  g.font = "130px 'IBM Plex Mono'"
  g.textAlign = 'right'
  g.fillText(number, 600, 270)
  g.fillStyle = '#6f867b'
  g.font = "34px 'IBM Plex Sans Variable'"
  g.textAlign = 'left'
  g.fillText(unit, 640, 270)
  g.fillStyle = '#50605a'
  g.fillText('Conductivity meter', 120, 410)
}

/** A meter with no way out. The camera reads its display, and nothing is recorded until a person says the number is right. */
export function Display({ id, step, act, raw }: StationProps) {
  const [value, setValue] = useState(step.typical),
    [busy, setBusy] = useState(false),
    [read, setRead] = useState<{ value?: number; confidence: number } | null>(null)
  const canvas = useRef<HTMLCanvasElement>(null)
  const say = useToast()
  useEffect(() => {
    if (canvas.current) draw(canvas.current, value.toFixed(2), step.unit ?? '')
  }, [value, step.unit])
  const look = async () => {
    setBusy(true)
    try {
      const image = canvas.current!.toDataURL('image/jpeg', 0.92)
      setRead(await raw<{ value?: number; confidence: number }>('display/look', { sampleId: id, step: step.key, unit: step.unit, image }))
    } catch (e) {
      say((e as Error).message, true)
    } finally {
      setBusy(false)
    }
  }
  const right = async () => {
    setBusy(true)
    await act('display/right')
    setRead(null)
    setBusy(false)
  }
  return (
    <Station
      title={step.label}
      help={step.help}
      controls={
        read ? (
          <div className="flex flex-wrap items-center gap-3">
            {read.value === undefined || read.value === null ? (
              <p className="text-bad">The camera couldn't read it.</p>
            ) : (
              <p className="text-lg">
                It reads <b className="font-mono font-medium">{read.value.toFixed(2)}</b>. Is that right?
              </p>
            )}
            <Button look="plain" onClick={() => setRead(null)}>
              No, take it again
            </Button>
            {read.value !== undefined && read.value !== null && (
              <Button onClick={right} busy={busy}>
                Yes, record it
              </Button>
            )}
          </div>
        ) : (
          <>
            <Slider
              label="What the meter shows"
              min={0.2}
              max={2}
              step={0.01}
              value={value}
              onChange={setValue}
              show={`${value.toFixed(2)} ${step.unit}`}
            />
            <Button onClick={look} busy={busy}>
              <Camera size={15} />
              Photograph it
            </Button>
          </>
        )
      }
    >
      <canvas
        ref={canvas}
        width={900}
        height={520}
        role="img"
        aria-label={`A meter showing ${value.toFixed(2)}`}
        className="w-full max-w-[460px] rounded-xl"
      />
    </Station>
  )
}
