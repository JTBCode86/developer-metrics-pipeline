import { useState } from 'react';
import { fetchLake } from './api.js';

const METRIC_LABELS = {
  commits: 'Commits',
  pull_requests: 'Pull requests',
  review_time_minutes: 'Tempo de review (min)',
};

const SAMPLE_DAY = '2026-05-19';

const formatDate = (value) => (value ? new Date(value).toLocaleString('pt-BR') : '-');

function isoDay(date) {
  return date.toISOString().slice(0, 10);
}

export default function LakeQuery() {
  const [form, setForm] = useState(() => {
    const today = new Date();
    const weekAgo = new Date(today.getTime() - 6 * 24 * 60 * 60 * 1000);
    return { from: isoDay(weekAgo), to: isoDay(today), developerId: '', metricType: '' };
  });
  const [state, setState] = useState({ status: 'idle' });

  const update = (field) => (event) => setForm({ ...form, [field]: event.target.value });

  async function handleSubmit(event) {
    event.preventDefault();
    setState({ status: 'loading' });
    try {
      const data = await fetchLake({
        from: form.from,
        to: form.to,
        developerId: form.developerId.trim(),
        metricType: form.metricType,
      });
      setState({ status: data.matched ? 'done' : 'empty', data });
    } catch (error) {
      setState({ status: 'error', message: error.message });
    }
  }

  const { data } = state;

  return (
    <>
      <form className="lake-form" onSubmit={handleSubmit}>
        <label>
          De
          <input type="date" value={form.from} onChange={update('from')} required />
        </label>
        <label>
          Até
          <input type="date" value={form.to} onChange={update('to')} required />
        </label>
        <label>
          Desenvolvedor
          <input value={form.developerId} onChange={update('developerId')} placeholder="todos" />
        </label>
        <label>
          Métrica
          <select value={form.metricType} onChange={update('metricType')}>
            <option value="">todas</option>
            {Object.entries(METRIC_LABELS).map(([value, label]) => (
              <option key={value} value={value}>{label}</option>
            ))}
          </select>
        </label>
        <button type="submit" disabled={state.status === 'loading'}>Consultar</button>
      </form>

      <p className="hint">
        Consulta os eventos gravados no data lake (S3), por período de até 31 dias.{' '}
        <button
          type="button"
          className="link"
          onClick={() => setForm({ ...form, from: SAMPLE_DAY, to: SAMPLE_DAY })}
        >
          Usar o dia dos dados de exemplo ({SAMPLE_DAY})
        </button>
      </p>

      {state.status === 'loading' && <p className="info">Consultando...</p>}
      {state.status === 'error' && <p className="info error">{state.message}</p>}
      {state.status === 'empty' && <p className="info">Nenhum evento no data lake para esse filtro.</p>}

      {state.status === 'done' && (
        <>
          <section className="cards">
            <div className="card">
              <span className="card-label">Eventos encontrados</span>
              <strong className="card-value">{data.matched}</strong>
            </div>
            {data.totals.map((total) => (
              <div className="card" key={total.metric_type}>
                <span className="card-label">{METRIC_LABELS[total.metric_type] ?? total.metric_type}</span>
                <strong className="card-value">{total.sum}</strong>
                <span className="card-label">{total.count} evento(s)</span>
              </div>
            ))}
          </section>

          <section className="panel">
            <h2>Eventos ({data.events.length}{data.events_truncated ? ` de ${data.matched}` : ''})</h2>
            {data.events_truncated && (
              <p className="hint">Mostrando os mais recentes; os totais acima consideram todos os eventos.</p>
            )}
            <div className="table-wrapper">
              <table>
                <thead>
                  <tr>
                    <th>Data</th>
                    <th>Desenvolvedor</th>
                    <th>Métrica</th>
                    <th>Valor</th>
                    <th>Repositório</th>
                    <th>Evento</th>
                  </tr>
                </thead>
                <tbody>
                  {data.events.map((item) => (
                    <tr key={item.event_id}>
                      <td>{formatDate(item.timestamp)}</td>
                      <td>{item.developer_id}</td>
                      <td>{METRIC_LABELS[item.metric_type] ?? item.metric_type}</td>
                      <td>{item.value}</td>
                      <td>{item.repository || '-'}</td>
                      <td className="mono">{item.event_id}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          </section>
        </>
      )}
    </>
  );
}
