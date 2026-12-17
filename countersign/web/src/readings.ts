import { type BoxEvent, num, type SampleFull } from './api'

/** How a reading is written everywhere in the app. */
export const decimalsFor = (d: SampleFull, step: string) =>
  d.method.fields.find((f) => f.step === step && (f.kind === 'number' || f.kind === 'count'))?.decimals ?? 2

export const show = (d: SampleFull, e: BoxEvent) =>
  e.value === undefined || e.value === null
    ? 'No count'
    : `${num(e.value, decimalsFor(d, e.step ?? ''))} ${e.type === 'photo' ? (e.value === 1 ? 'spot' : 'spots') : (e.unit ?? '')}`.trim()
