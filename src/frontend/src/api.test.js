import { afterEach, describe, expect, it, vi } from 'vitest';
import { fetchDeveloper, fetchLake } from './api.js';

const json = (status, body) => ({ ok: status < 400, status, json: async () => body });

afterEach(() => vi.unstubAllGlobals());

describe('fetchDeveloper', () => {
  it('combina resumo e eventos e codifica o id', async () => {
    const fetchMock = vi.fn()
      .mockResolvedValueOnce(json(200, { total_commits: 3 }))
      .mockResolvedValueOnce(json(200, [{ event_id: '1' }]));
    vi.stubGlobal('fetch', fetchMock);

    const result = await fetchDeveloper('ana silva');

    expect(fetchMock).toHaveBeenCalledWith('/api/metrics/ana%20silva/summary');
    expect(result).toEqual({ summary: { total_commits: 3 }, events: [{ event_id: '1' }] });
  });

  it('retorna resumo nulo e lista vazia quando o desenvolvedor não existe', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(json(404, null)));

    expect(await fetchDeveloper('x')).toEqual({ summary: null, events: [] });
  });

  it('lança erro em falhas HTTP', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(json(500, {})));

    await expect(fetchDeveloper('x')).rejects.toThrow('HTTP 500');
  });
});

describe('fetchLake', () => {
  it('envia apenas os filtros preenchidos', async () => {
    const fetchMock = vi.fn().mockResolvedValue(json(200, { matched: 0 }));
    vi.stubGlobal('fetch', fetchMock);

    await fetchLake({ from: '2026-05-19', to: '2026-05-19', developerId: '', metricType: 'commits' });

    const url = new URL(fetchMock.mock.calls[0][0], 'http://x');
    expect(url.pathname).toBe('/api/lake/events');
    expect(url.searchParams.get('metric_type')).toBe('commits');
    expect(url.searchParams.has('developer_id')).toBe(false);
  });

  it('usa a mensagem de erro devolvida pela API', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(json(400, { message: 'Período inválido' })));

    await expect(fetchLake({ from: 'a', to: 'b' })).rejects.toThrow('Período inválido');
  });
});
