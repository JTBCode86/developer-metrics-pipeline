const REPO = 'https://github.com/JTBCode86/developer-metrics-pipeline';

const FLOW = [
  { name: 'Evento bruto', detail: 'Fila SQS raw-events' },
  { name: 'Processor', detail: 'Valida e enriquece' },
  { name: 'Aggregator', detail: 'Idempotência, totais no DynamoDB e API REST' },
  { name: 'DataLake', detail: 'Grava um objeto por evento no S3' },
];

const TABS = [
  { name: 'Desenvolvedor', description: 'Resumo e eventos de um desenvolvedor.' },
  { name: 'Data lake', description: 'Consulta histórica dos eventos gravados no S3.' },
  { name: 'Observabilidade', description: 'Alertas ativos, traces e o dashboard do Grafana.' },
];

const STACK = [
  'C# / .NET 10 LTS',
  'SQS, DynamoDB e S3 (LocalStack)',
  'Docker Compose',
  'Prometheus, Grafana e Alertmanager',
  'OpenTelemetry e Jaeger',
  'React e nginx',
  'Terraform',
];

export default function About() {
  return (
    <>
      <section className="panel">
        <h2>O que é este projeto</h2>
        <p>
          Pipeline orientado a eventos que coleta, valida, agrega e expõe métricas de produtividade de
          desenvolvedores: commits, pull requests e tempo de review. É a resposta a um case técnico de
          desenvolvedor pleno, implementada em C# por acordo com a área.
        </p>
        <p>
          Os eventos que falham na validação vão para filas de mensagens mortas (DLQs) e podem ser
          reprocessados. Os eventos válidos também alimentam um data lake para análise histórica.
        </p>
      </section>

      <section className="panel">
        <h2>Como os dados fluem</h2>
        <ol className="flow">
          {FLOW.map((step) => (
            <li key={step.name}>
              <strong>{step.name}</strong>
              <span>{step.detail}</span>
            </li>
          ))}
        </ol>
      </section>

      <section className="panel">
        <h2>Neste portal</h2>
        <ul className="plain">
          {TABS.map((tab) => (
            <li key={tab.name}>
              <strong>{tab.name}:</strong> {tab.description}
            </li>
          ))}
        </ul>
      </section>

      <section className="panel">
        <h2>Tecnologias</h2>
        <div className="links">
          {STACK.map((item) => (
            <span key={item} className="chip">
              {item}
            </span>
          ))}
        </div>
      </section>

      <section className="panel">
        <h2>Documentação</h2>
        <div className="links">
          <a href={`${REPO}/blob/main/README.md`} target="_blank" rel="noreferrer">
            README do projeto
          </a>
          <a
            href={`${REPO}/blob/main/src/case-entrevista-desenvolvedor-pleno.md`}
            target="_blank"
            rel="noreferrer"
          >
            Requisitos do case
          </a>
          <a href={REPO} target="_blank" rel="noreferrer">
            Repositório
          </a>
        </div>
      </section>
    </>
  );
}
