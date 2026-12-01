import { cleanup, render, screen } from '@testing-library/react';
import { afterEach, describe, expect, it } from 'vitest';
import About from './About.jsx';

afterEach(cleanup);

describe('About', () => {
  it('apresenta o projeto e os links de documentação', () => {
    render(<About />);

    expect(screen.getByText('O que é este projeto')).toBeTruthy();
    expect(screen.getByText('Processor')).toBeTruthy();
    expect(screen.getByRole('link', { name: 'README do projeto' }).getAttribute('href')).toMatch(/README\.md$/);
    expect(screen.getByRole('link', { name: 'Requisitos do case' }).getAttribute('href')).toMatch(
      /case-entrevista-desenvolvedor-pleno\.md$/,
    );
  });
});
