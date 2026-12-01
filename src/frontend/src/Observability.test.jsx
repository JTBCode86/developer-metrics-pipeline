import { cleanup, render, screen } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import Observability from './Observability.jsx';

afterEach(() => {
  cleanup();
  vi.unstubAllGlobals();
});

const stubFetch = (response) => vi.stubGlobal('fetch', vi.fn().mockResolvedValue(response));

describe('Observability', () => {
  it('lista os alertas ativos', async () => {
    stubFetch({
      ok: true,
      status: 200,
      json: async () => [
        {
          fingerprint: 'a1',
          labels: { alertname: 'ServiceDown', severity: 'critical' },
          annotations: { summary: 'Serviço processor fora do ar' },
        },
      ],
    });
    render(<Observability />);

    expect(await screen.findByText('ServiceDown')).toBeTruthy();
    expect(screen.getByText('Serviço processor fora do ar')).toBeTruthy();
    expect(screen.getByTitle('Dashboard Grafana')).toBeTruthy();
  });

  it('informa quando não há alertas', async () => {
    stubFetch({ ok: true, status: 200, json: async () => [] });
    render(<Observability />);

    expect(await screen.findByText(/nenhum alerta ativo/i)).toBeTruthy();
  });

  it('mostra erro quando o Alertmanager não responde', async () => {
    stubFetch({ ok: false, status: 502, json: async () => ({}) });
    render(<Observability />);

    expect(await screen.findByText(/HTTP 502/)).toBeTruthy();
  });
});
