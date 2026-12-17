import { describe, expect, it } from 'vitest'
import { type BoxEvent, type Method, refOf, refsIn, stickersIn } from './api'

const event = (e: Partial<BoxEvent>): BoxEvent => ({
  boxId: 'BOX-01',
  seq: 1,
  type: 'weight',
  at: 0,
  hash: '',
  prevHash: '',
  signature: '',
  ...e,
})
const method = { fields: [{ key: 'smp', step: 'smp', kind: 'number', decimals: 2 }] } as unknown as Method

describe('stickers', () => {
  const reading = event({ seq: 7, step: 'smp', sampleId: 'S-1', value: 250.3, unit: 'mg', hash: 'abcdef0123456789' })

  it('prints the same code the server reads: version, box, record, start of its hash, print', () => {
    const [s] = stickersIn([reading, event({ seq: 8, type: 'label', value: 7, unit: 'print 2' })], method)
    expect(s.face.code).toBe('CS1:BOX-01:7:ABCDEF012345:2')
    expect(s.face.reading).toBe('250.30 mg')
  })

  it('ignores a label whose reading came from another box', () => {
    expect(stickersIn([reading, event({ boxId: 'BOX-02', seq: 8, type: 'label', value: 7 })], method)).toEqual([])
  })
})

describe('record names', () => {
  it('keeps two boxes with the same number apart', () => {
    const refs = refsIn({ seqs: 'BOX-01:5,BOX-01:9' })
    expect(refs.has(refOf(event({ seq: 5 })))).toBe(true)
    expect(refs.has(refOf(event({ boxId: 'BOX-02', seq: 5 })))).toBe(false)
  })

  it('treats a problem with no records as having none', () => expect(refsIn({ seqs: '' }).size).toBe(0))
})
