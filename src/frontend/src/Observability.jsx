import { useCallback, useEffect, useState } from 'react';
import { fetchAlerts } from './api.js';

const REFRESH_MS = 15000;

const TOOLS = [
  { name: 'Grafana', url: 'http://localhost:3001/d/developer-metrics-pipeline' },
  { name: 'Jaeger (traces)', url: 'http://localhost:16686' },
  { name: 'Prometheus', url: 'http://localhost:9090/alerts' },
  { name: 'Alertmanager', url: 'http://localhost:9093' },
];

const GRAFANA_EMBED = 'http://localhost:3001/d/developer-metrics-pipeline?orgId=1&kiosk&refresh=10s';

export default function Observability() {
  const [state, setState] = useState({ status: 'loading' });

  const load = useCallback(async () => {
    try {
      setState({ status: 'done', alerts: await fetchAlerts() });
    } catch (error) {
      setState({ status: 'error', message: error.message });
    }
  }, []);

  useEffect(() => {
    load();
    const timer = setInterval(load, REFRESH_MS);
    return () => clearInterval(timer);
  }, [load]);

  return (
    <>
      <section className="panel">
        <h2>Alertas ativos</h2>
        {state.status === 'loading' && <p className="info">Carregando...</p>}
        {state.status === 'error' && <p className="info error">{state.message}</p>}
        {state.status === 'done' && state.alerts.length === 0 && (
          <p className="info ok">Nenhum alerta ativo. Pipeline saudável.</p>
        )}
        {state.status === 'done' && state.alerts.length > 0 && (
          <ul className="alerts">
            {state.alerts.map((alert) => (
              <li key={alert.fingerprint} className={`alert ${alert.labels.severity ?? ''}`}>
                <strong>{alert.labels.alertname}</strong>
                <span>{alert.annotations.summary ?? alert.annotations.description}</span>
              </li>
            ))}
          </ul>
        )}
      </section>

      <section className="panel">
        <h2>Ferramentas</h2>
        <div className="links">
          {TOOLS.map((tool) => (
            <a key={tool.name} href={tool.url} target="_blank" rel="noreferrer">
              {tool.name}
            </a>
          ))}
        </div>
      </section>

      <section className="panel">
        <h2>Dashboard do pipeline</h2>
        <iframe className="dashboard" title="Dashboard Grafana" src={GRAFANA_EMBED} />
      </section>
    </>
  );
}
