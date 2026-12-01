async function request(path) {
  const response = await fetch(`/api${path}`);
  if (response.status === 404) return null;
  if (!response.ok) throw new Error(`Falha na API (HTTP ${response.status})`);
  return response.json();
}

export async function fetchDeveloper(developerId) {
  const id = encodeURIComponent(developerId);
  const [summary, events] = await Promise.all([
    request(`/metrics/${id}/summary`),
    request(`/metrics/${id}`),
  ]);
  return { summary, events: events ?? [] };
}

export async function fetchAlerts() {
  const response = await fetch('/alertmanager/alerts?active=true&silenced=false&inhibited=false');
  if (!response.ok) throw new Error(`Falha ao consultar o Alertmanager (HTTP ${response.status})`);
  return response.json();
}

export async function fetchLake({ from, to, developerId, metricType }) {
  const params = new URLSearchParams({ from, to });
  if (developerId) params.set('developer_id', developerId);
  if (metricType) params.set('metric_type', metricType);

  const response = await fetch(`/api/lake/events?${params}`);
  if (!response.ok) {
    const body = await response.json().catch(() => ({}));
    throw new Error(body.message ?? `Falha na API (HTTP ${response.status})`);
  }
  return response.json();
}
