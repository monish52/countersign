import { useParams } from 'react-router-dom'
import { Pick } from './bench/Pick'
import { Work } from './bench/Work'

/** Choose a sample, then do its test. The pieces are in the bench folder. */
export default function Bench() {
  const { id } = useParams()
  return id ? <Work key={id} id={id} /> : <Pick />
}
