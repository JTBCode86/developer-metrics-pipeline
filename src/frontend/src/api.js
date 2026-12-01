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
