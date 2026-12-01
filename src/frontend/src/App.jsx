import { useState } from 'react';
import { fetchDeveloper } from './api.js';
import About from './About.jsx';
import LakeQuery from './LakeQuery.jsx';
import Observability from './Observability.jsx';

const METRIC_LABELS = {
  commits: 'Commits',
  pull_requests: 'Pull requests',
  review_time_minutes: 'Tempo de review (min)',
};

const formatDate = (value) => (value ? new Date(value).toLocaleString('pt-BR') : '-');

function Card({ label, value }) {
  return (
    <div className="card">
      <span className="card-label">{label}</span>
      <strong className="card-value">{value}</strong>
    </div>
  );
}

export default function App() {
  const [developerId, setDeveloperId] = useState('');
  const [state, setState] = useState({ status: 'idle' });
  const [tab, setTab] = useState('about');

  async function handleSubmit(event) {
    event.preventDefault();
    const id = developerId.trim();
    if (!id) return;

    setState({ status: 'loading' });
    try {
      const data = await fetchDeveloper(id);
      setState(data.summary ? { status: 'done', ...data } : { status: 'empty', id });
    } catch (error) {
      setState({ status: 'error', message: error.message });
    }
  }

  const { summary, events } = state;

  return (
    <>
      <header className="header">
        <h1>Developer Metrics</h1>
        <span>Pipeline de métricas de desenvolvedores</span>
      </header>

      <main className="container">
        <nav className="tabs" role="tablist">
          <button
            role="tab"
            aria-selected={tab === 'about'}
            className={tab === 'about' ? 'active' : ''}
            onClick={() => setTab('about')}
          >
            Sobre
          </button>
          <button
            role="tab"
            aria-selected={tab === 'developer'}
            className={tab === 'developer' ? 'active' : ''}
            onClick={() => setTab('developer')}
          >
            Desenvolvedor
          </button>
          <button
            role="tab"
            aria-selected={tab === 'lake'}
            className={tab === 'lake' ? 'active' : ''}
            onClick={() => setTab('lake')}
          >
            Data lake
          </button>
          <button
            role="tab"
            aria-selected={tab === 'observability'}
            className={tab === 'observability' ? 'active' : ''}
            onClick={() => setTab('observability')}
          >
            Observabilidade
          </button>
        </nav>

        {tab === 'about' && <About />}
        {tab === 'lake' && <LakeQuery />}
        {tab === 'observability' && <Observability />}

        {tab === 'developer' && (
          <>
        <form className="search" onSubmit={handleSubmit}>
          <input
            value={developerId}
            onChange={(e) => setDeveloperId(e.target.value)}
            placeholder="ID do desenvolvedor (ex.: dev-001)"
            aria-label="ID do desenvolvedor"
          />
          <button type="submit" disabled={state.status === 'loading'}>
            Buscar
          </button>
        </form>

        {state.status === 'loading' && <p className="info">Carregando...</p>}
        {state.status === 'error' && <p className="info error">{state.message}</p>}
        {state.status === 'empty' && (
          <p className="info">Nenhuma métrica encontrada para "{state.id}".</p>
        )}

        {state.status === 'done' && (
          <>
            <section className="cards">
              <Card label="Commits" value={summary.total_commits} />
              <Card label="Pull requests" value={summary.total_pull_requests} />
              <Card label="Tempo médio de review (min)" value={summary.avg_review_time_minutes} />
              <Card label="Eventos processados" value={summary.events_processed} />
              <Card label="Última atividade" value={formatDate(summary.last_activity)} />
            </section>

            <section className="panel">
              <h2>Eventos ({events.length})</h2>
              <div className="table-wrapper">
                <table>
                  <thead>
                    <tr>
                      <th>Data</th>
                      <th>Métrica</th>
                      <th>Valor</th>
                      <th>Repositório</th>
                      <th>Evento</th>
                    </tr>
                  </thead>
                  <tbody>
                    {events.map((item) => (
                      <tr key={item.event_id}>
                        <td>{formatDate(item.timestamp)}</td>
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
        )}
      </main>

      <footer className="footer">
        Projeto de avaliação técnica, inspirado na identidade visual do Itaú.
      </footer>
    </>
  );
}
