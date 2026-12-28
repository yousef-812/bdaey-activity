import { useEffect, useState } from 'react';
import { ApiError, api, type Terms as TermsVersion, type TermsInput } from './api';
import { monthInWords, termsTiming } from './month';

const FIELDS = [
  { key: 'baseMonthlyPrice', label: 'Base subscription, per month' },
  { key: 'commissionRatePercent', label: 'Commission on online sales, percent' },
  { key: 'extraBranchMonthlyPrice', label: 'Each offline branch beyond the included ones, per month' },
  { key: 'facebookMonthlyPrice', label: 'Facebook page and campaigns, per month' },
  { key: 'onlineGraceDays', label: 'Days of grace before the online shop stops' },
  { key: 'offlineGraceDays', label: 'Days of grace before the branches stop' },
] as const;

type Draft = Record<(typeof FIELDS)[number]['key'], string> & { month: string };

const emptyDraft: Draft = {
  month: '',
  baseMonthlyPrice: '',
  commissionRatePercent: '',
  extraBranchMonthlyPrice: '',
  facebookMonthlyPrice: '',
  onlineGraceDays: '',
  offlineGraceDays: '',
};

function number(value: string): number {
  return Number(value === '' ? '0' : value);
}

export default function Terms() {
  const [current, setCurrent] = useState<TermsVersion | null>(null);
  const [history, setHistory] = useState<TermsVersion[]>([]);
  const [draft, setDraft] = useState<Draft>(emptyDraft);
  const [message, setMessage] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    void (async () => {
      try {
        setHistory(await api.terms());
      } catch (failure) {
        setError(failure instanceof ApiError ? failure.message : 'Could not read the terms.');
      }

      try {
        setCurrent(await api.currentTerms());
      } catch {
        // No terms in force yet is a state, not a failure: the form below is how they arrive.
        setCurrent(null);
      }
    })();
  }, []);

  async function submit(event: React.FormEvent) {
    event.preventDefault();
    setMessage(null);
    setError(null);

    if (draft.month === '') {
      setError('Pick the month the new terms start in.');
      return;
    }

    const [year, month] = draft.month.split('-');
    const input: TermsInput = {
      baseMonthlyPrice: number(draft.baseMonthlyPrice),
      commissionRatePercent: number(draft.commissionRatePercent),
      extraBranchMonthlyPrice: number(draft.extraBranchMonthlyPrice),
      facebookMonthlyPrice: number(draft.facebookMonthlyPrice),
      onlineGraceDays: number(draft.onlineGraceDays),
      offlineGraceDays: number(draft.offlineGraceDays),
      effectiveYear: Number(year),
      effectiveMonthOfYear: Number(month),
    };

    try {
      const created = await api.createTerms(input);
      setHistory(await api.terms());
      setDraft(emptyDraft);
      setMessage(
        `Saved. These terms start in ${monthInWords(created.effectiveMonth)}, and what is in force today does not change until then.`,
      );
    } catch (failure) {
      if (failure instanceof ApiError && failure.status === 409) {
        setError(`${monthInWords(`${input.effectiveYear}-${String(input.effectiveMonthOfYear).padStart(2, '0')}`)} already has terms. Pick another month.`);
        return;
      }

      if (failure instanceof ApiError && failure.status === 400) {
        setError('That month has already started. New terms can only start this month or later.');
        return;
      }

      setError(failure instanceof ApiError ? failure.message : 'Could not save the terms.');
    }
  }

  return (
    <section>
      <h2>Terms</h2>

      <div className="panel">
        <h3>In force today</h3>
        {current === null ? (
          <p className="muted">No terms are in force yet. The first ones you set below start the month you pick.</p>
        ) : (
          <>
            <p className="muted">From {monthInWords(current.effectiveMonth)}.</p>
            <dl className="numbers">
              {FIELDS.map((field) => (
                <div key={field.key}>
                  <dt>{field.label}</dt>
                  <dd>{current[field.key]}</dd>
                </div>
              ))}
            </dl>
          </>
        )}
      </div>

      <form className="panel" onSubmit={submit}>
        <h3>New terms</h3>
        <p className="muted">
          They start on the first day of the month you pick. Until that month arrives, the numbers in force today keep
          applying, and every invoice already issued stays exactly as it was.
        </p>

        <label>
          Starting month
          <input
            type="month"
            value={draft.month}
            onChange={(event) => setDraft({ ...draft, month: event.target.value })}
            required
          />
        </label>

        {FIELDS.map((field) => (
          <label key={field.key}>
            {field.label}
            <input
              type="number"
              min="0"
              step="0.01"
              value={draft[field.key]}
              onChange={(event) => setDraft({ ...draft, [field.key]: event.target.value })}
              required
            />
          </label>
        ))}

        <button type="submit">Save these terms</button>

        {message === null ? null : <p className="ok">{message}</p>}
        {error === null ? null : <p className="bad">{error}</p>}
      </form>

      <div className="panel">
        <h3>History</h3>
        <p className="muted">Read only. A version is never edited or removed: an invoice keeps the one it was priced from.</p>
        <table>
          <thead>
            <tr>
              <th>Month</th>
              <th>Base</th>
              <th>Commission %</th>
              <th>Extra branch</th>
              <th>Facebook</th>
              <th>Online grace</th>
              <th>Offline grace</th>
            </tr>
          </thead>
          <tbody>
            {history.map((version) => (
              <tr key={version.id}>
                <td>
                  {monthInWords(version.effectiveMonth)}
                  <span className="muted"> — {termsTiming(version.effectiveMonth)}</span>
                </td>
                <td>{version.baseMonthlyPrice}</td>
                <td>{version.commissionRatePercent}</td>
                <td>{version.extraBranchMonthlyPrice}</td>
                <td>{version.facebookMonthlyPrice}</td>
                <td>{version.onlineGraceDays}</td>
                <td>{version.offlineGraceDays}</td>
              </tr>
            ))}
          </tbody>
        </table>
        {history.length === 0 ? <p className="muted">Nothing yet.</p> : null}
      </div>
    </section>
  );
}
