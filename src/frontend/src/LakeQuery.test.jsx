import { cleanup, render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, describe, expect, it, vi } from 'vitest';
import LakeQuery from './LakeQuery.jsx';

const result = {
  matched: 2,
  totals: [{ metric_type: 'commits', count: 2, sum: 17 }],
  events: [
    { event_id: 'e1', developer_id: 'jean', metric_type: 'commits', value: 5, repository: 'repo', timestamp: '2026-05-19T10:00:00Z' },
    { event_id: 'e2', developer_id: 'jean', metric_type: 'commits', value: 12, repository: '', timestamp: '2026-05-19T10:15:00Z' },
  ],
  events_truncated: false,
};

afterEach(() => {
  cleanup();
  vi.unstubAllGlobals();
});

describe('LakeQuery', () => {
  it('consulta o data lake e mostra totais e eventos', async () => {
    const fetchMock = vi.fn().mockResolvedValue({ ok: true, status: 200, json: async () => result });
    vi.stubGlobal('fetch', fetchMock);
    const user = userEvent.setup();
    render(<LakeQuery />);

    await user.click(screen.getByRole('button', { name: /usar o dia/i }));
    await user.click(screen.getByRole('button', { name: 'Consultar' }));

    expect(await screen.findByText('Eventos encontrados')).toBeTruthy();
    expect(screen.getByText('17')).toBeTruthy();
    expect(screen.getByText('e1')).toBeTruthy();
    expect(fetchMock.mock.calls[0][0]).toContain('from=2026-05-19&to=2026-05-19');
  });

  it('avisa quando nada é encontrado', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue({
      ok: true, status: 200, json: async () => ({ ...result, matched: 0, totals: [], events: [] }),
    }));
    const user = userEvent.setup();
    render(<LakeQuery />);

    await user.click(screen.getByRole('button', { name: 'Consultar' }));

    expect(await screen.findByText(/nenhum evento no data lake/i)).toBeTruthy();
  });

  it('mostra a mensagem de erro da API', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue({
      ok: false, status: 503, json: async () => ({ message: 'Data lake indisponível' }),
    }));
    const user = userEvent.setup();
    render(<LakeQuery />);

    await user.click(screen.getByRole('button', { name: 'Consultar' }));

    expect(await screen.findByText('Data lake indisponível')).toBeTruthy();
  });
});
