import type { Finding } from '../../api'
import { LinkButton, SeverityPill, needsText } from '../../ui'

export function Problems({
  findings,
  status,
  hasSheet,
  direct,
  finished,
  canDecide,
}: {
  findings: Finding[]
  status: string
  hasSheet: boolean
  /** A test without paper, which is checked once the analyst signs it. */
  direct: boolean
  finished: boolean
  canDecide: boolean
}) {
  return (
    <section className="card p-4">
      <h2 className="mb-3 text-lg font-semibold">
        {findings.length === 0
          ? direct
            ? finished
              ? 'Nothing to decide'
              : 'Not finished yet'
            : hasSheet && status !== 'confirm'
              ? 'Paper and machines agree'
              : 'Not checked yet'
          : findings.length === 1
            ? 'One problem found'
            : `${findings.length} problems found`}
      </h2>
      {findings.length === 0 && (
        <p className="text-soft">
          {direct
            ? finished
              ? 'Every reading was used, and every step was done.'
              : 'Problems appear here once the analyst signs the test.'
            : status === 'confirm'
              ? 'A person has to confirm the reading first.'
              : hasSheet
                ? 'Every entry that a machine can back up matches.'
                : 'Problems appear here once the sheet is added.'}
        </p>
      )}
      <ul className="space-y-3">
        {findings.map((f, i) => (
          <li key={f.id} data-guide={i === 0 ? 'problem' : undefined} className="border-t border-line pt-3 first:border-0 first:pt-0">
            <div className="mb-1.5 flex flex-wrap gap-1.5">
              <SeverityPill severity={f.severity} />
              {f.status !== 'open' && (
                <span className="text-[13px] text-soft">
                  {f.status === 'confirmed' ? 'Confirmed' : 'Cleared'} by {f.decidedBy}
                </span>
              )}
            </div>
            <p className="font-medium">{f.title}</p>
            <p className="text-sm text-soft">{f.reason && f.status !== 'open' ? f.reason : f.detail}</p>
            {f.status === 'open' && (
              <div className="mt-2 flex items-center justify-between gap-2">
                <span className="text-[13px] text-soft">{direct ? '' : needsText[f.needs]}</span>
                {canDecide && (
                  <LinkButton to={`/review?id=${f.id}`} look="plain">
                    Decide
                  </LinkButton>
                )}
              </div>
            )}
          </li>
        ))}
      </ul>
    </section>
  )
}
