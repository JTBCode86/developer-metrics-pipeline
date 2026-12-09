# Developer Metrics Pipeline

[![CI](https://github.com/JTBCode86/developer-metrics-pipeline/actions/workflows/ci.yml/badge.svg)](https://github.com/JTBCode86/developer-metrics-pipeline/actions/workflows/ci.yml)
![.NET 10](https://img.shields.io/badge/.NET-10-512BD4)
[![Cobertura](https://img.shields.io/endpoint?url=https%3A%2F%2Fraw.githubusercontent.com%2FJTBCode86%2Fdeveloper-metrics-pipeline%2Fbadges%2Fcoverage.json)](https://github.com/JTBCode86/developer-metrics-pipeline/actions/workflows/ci.yml)
![Docker Compose](https://img.shields.io/badge/Docker-Compose-2496ED)

Pipeline orientado a eventos que coleta, valida, agrega e expõe métricas de produtividade de desenvolvedores (commits, pull requests e tempo de review). Escrito em **C# / .NET 10 LTS** e executado localmente com **Docker Compose** e **LocalStack** (SQS, DynamoDB e S3).

> **Requisitos do case:** [src/case-entrevista-desenvolvedor-pleno.md](src/case-entrevista-desenvolvedor-pleno.md)
>
> **Nota:** o case sugere Go; este projeto foi implementado em C# por acordo com a área.

## Sumário

1. [🔭 Visão geral](#-visão-geral)
2. [🎬 Demonstração](#-demonstração)
3. [🚀 Início rápido](#-início-rápido)
4. [🧩 Arquitetura](#-arquitetura)
5. [🧠 Decisões e trade-offs](#-decisões-e-trade-offs)
6. [🔌 Uso: API e front-end](#-uso-api-e-front-end)
7. [📈 Observabilidade](#-observabilidade)
8. [💾 Data lake](#-data-lake)
9. [✅ Testes e CI](#-testes-e-ci)
10. [🔧 Configuração](#-configuração)
11. [🏭 Possível implantação em produção](#-possível-implantação-em-produção)
12. [📁 Estrutura do repositório](#-estrutura-do-repositório)
13. [🚧 Limitações e próximos passos](#-limitações-e-próximos-passos)
14. [🤖 Uso de IA no desenvolvimento](#-uso-de-ia-no-desenvolvimento)

## 🔭 Visão geral

Os requisitos do desafio estão descritos em [src/case-entrevista-desenvolvedor-pleno.md](src/case-entrevista-desenvolvedor-pleno.md). O pipeline recebe eventos brutos em uma fila, valida e enriquece cada um, agrega os totais por desenvolvedor e os disponibiliza por API REST e por uma interface web. Os eventos também alimentam um data lake para análise histórica.

### Funcionalidades

- Ingestão por SQS, com validação do contrato e enriquecimento dos eventos.
- Processamento concorrente (workers configuráveis) com retry e backoff exponencial.
- Dead-letter queues (DLQ) para mensagens que falham repetidamente, com script de reenvio (redrive).
- Idempotência por `event_id`: entregas duplicadas não alteram os totais.
- Agregação por desenvolvedor no DynamoDB e API REST (Swagger).
- Encerramento gracioso: o trabalho já aceito é concluído antes de parar.
- Data lake em S3 com consulta por período, desenvolvedor e métrica (API e front-end), além de front-end React e observabilidade com Prometheus, Grafana, regras de alerta e traces distribuídos (OpenTelemetry/Jaeger).
- CI com testes unitários e teste de integração ponta a ponta; `main` protegida.

## 🎬 Demonstração

**Usabilidade: portal com aba Sobre e consulta de desenvolvedor**

![Demonstração do front-end](docs/images/frontend-demo.gif)

**Consulta ao data lake: filtros por período, desenvolvedor e métrica sobre os eventos gravados no S3**

![Demonstração da consulta ao data lake](docs/images/datalake-demo.gif)

**Observabilidade: dashboard do Grafana durante uma carga de eventos** (acelerado; os eventos inválidos aparecem nas DLQs)

![Demonstração do dashboard de observabilidade](docs/images/observability-demo.gif)

**Portal: aba Observabilidade com alertas ativos, links das ferramentas e o dashboard do Grafana embutido** (aqui com o Processor parado, para gerar alertas)

![Demonstração da aba Observabilidade do portal](docs/images/portal-observability-demo.gif)

## 🚀 Início rápido

Pré-requisitos: Docker Desktop com Docker Compose. O .NET 10 SDK e o Python 3 só são necessários para rodar testes localmente.

```bash
docker compose up --build
```

O LocalStack cria filas, DLQs, tabelas e bucket e carrega 20 mensagens de exemplo (inclui eventos inválidos e duplicados).

### Imagens no GitHub Container Registry

O workflow [`publish-packages.yml`](.github/workflows/publish-packages.yml) publica imagens versionadas do Processor, Aggregator, DataLake e front-end no GHCR para releases estáveis cujo commit está na `main` e passou no CI. Para uma release já existente, execute o workflow manualmente pela `main` e informe sua tag, por exemplo `v1.0.2`. A publicação das quatro imagens é independente: confira o resultado de cada job se uma falhar.

As imagens `v1.0.2` foram publicadas antes da migração e continuam usando .NET 9. Após integrar esta atualização, publique uma nova release estável para gerar imagens baseadas em .NET 10; nos comandos abaixo, substitua `v1.0.2` pela nova tag.

Após a publicação e a liberação de acesso aos pacotes, as imagens podem ser obtidas com:

```bash
docker pull ghcr.io/jtbcode86/developer-metrics-pipeline/processor:v1.0.2
docker pull ghcr.io/jtbcode86/developer-metrics-pipeline/aggregator:v1.0.2
docker pull ghcr.io/jtbcode86/developer-metrics-pipeline/datalake:v1.0.2
docker pull ghcr.io/jtbcode86/developer-metrics-pipeline/frontend:v1.0.2
```

Novos pacotes podem ser privados por padrão; para acesso público sem autenticação, altere a visibilidade de cada pacote nas configurações do GitHub. O Compose padrão continua construindo as imagens localmente e precisa dos demais serviços e arquivos de configuração do repositório.

| Serviço | URL |
|---|---|
| Front-end | http://localhost:3000 |
| API / Swagger | http://localhost:5001 / http://localhost:5001/swagger |
| Grafana | http://localhost:3001 |
| Prometheus | http://localhost:9090 |
| Alertmanager | http://localhost:9093 |
| Jaeger (traces) | http://localhost:16686 |

Para encerrar e limpar containers e rede:

```bash
docker compose down
```

## 🧩 Arquitetura

**Fluxo de um evento (animação)**

![Fluxo de um evento pelo pipeline](docs/images/flow-demo.gif)

O evento válido (laranja) entra pela fila `raw-events`, é validado pelo Processor, agregado e gravado no DynamoDB e, por fim, entregue ao data lake no S3. O evento inválido (vermelho) é rejeitado e vai para a `raw-events-dlq`.

**Fluxo de dados**

```mermaid
flowchart LR
    SEED["Seed / produtores"] -->|eventos brutos| RAW[("SQS<br/>raw-events")]
    RAW --> PROC["Processor<br/>valida e enriquece"]
    PROC --> PRCQ[("SQS<br/>processed-events")]
    PRCQ --> AGG["Aggregator<br/>idempotência, agregação e API"]
    AGG -->|transação| DDB[("DynamoDB<br/>events + developer_summary")]
    AGG -->|"evento novo<br/>(melhor esforço)"| LAKEQ[("SQS<br/>datalake-events")]
    LAKEQ --> LAKE["DataLake"]
    LAKE --> S3[("S3<br/>events/dt=AAAA-MM-DD/")]
    S3 -. "GET /lake/events" .-> AGG
    UI["Front-end<br/>React + nginx"] -->|"/api"| AGG
    RAW & PRCQ & LAKEQ -. "3 falhas" .-> DLQ[("DLQs")]
    DLQ -. "redrive-dlq.sh" .-> RAW
```

**Observabilidade**

```mermaid
flowchart LR
    PROC["Processor"] & AGG["Aggregator"] & LAKE["DataLake"] -. "/metrics" .-> PROM["Prometheus<br/>métricas e alertas"]
    PROM --> GRAF["Grafana<br/>dashboard"]
    PROC & AGG & LAKE -. "traces OTLP" .-> JAEGER["Jaeger<br/>traces"]
```
### Componentes

| Componente | Responsabilidade | Porta local |
|---|---|---|
| **Processor** | Consome `raw-events`, valida o contrato, enriquece (`processed_at`, `processor_id`) e publica em `processed-events`. | 5000 |
| **Aggregator** | Consome `processed-events`, persiste evento e totais de forma idempotente e serve a API (inclusive a consulta ao data lake). | 5001 |
| **DataLake** | Consome `datalake-events` e grava um objeto por evento no S3. | – |
| **Front-end** | Interface de consulta com quatro abas, Sobre, Desenvolvedor, Data lake e Observabilidade (React + Vite, servida por nginx com proxy para a API). | 3000 |
| **Prometheus / Grafana / Alertmanager** | Coleta de métricas, dashboard provisionado e roteamento de alertas. | 9090 / 3001 / 9093 |
| **Jaeger** | Recebe os traces (OTLP) e mostra o caminho de um evento pelos três serviços. | 16686 |
| **LocalStack** | SQS, DynamoDB e S3 locais, provisionados por `init-aws.sh`. | 4566 |

### Contrato do evento

```json
{
  "event_id": "3f2504e0-4f89-11d3-9a0c-0305e82c3301",
  "developer_id": "jean-dev",
  "metric_type": "commits",
  "value": 5,
  "repository": "org/api-payment",
  "timestamp": "2026-05-19T07:00:00Z"
}
```

- `metric_type`: `commits`, `pull_requests` ou `review_time_minutes`.
- `event_id` deve ser um GUID. `value` é obrigatório (zero é válido), não pode ser negativo e, para `review_time_minutes`, não pode exceder 1440.
- Mensagens inválidas, inclusive sem `value`, são rejeitadas pelos dois serviços e acabam na DLQ.

### Garantias de entrega

- **At-least-once + idempotência:** o SQS pode entregar duas vezes; a gravação do evento e a atualização dos totais acontecem em uma transação DynamoDB condicionada a `attribute_not_exists(event_id)`. Uma duplicata não altera os totais.
- **Recuperação de `last_activity`:** esse campo é atualizado depois da transação. Se a atualização falhar, a mensagem é repetida e o Aggregator usa o evento já persistido (não o conteúdo da duplicata) para reparar a data.
- **Retry e DLQ:** falhas reagendam a mensagem com backoff exponencial (5s, 10s, 20s... até 300s) via `ChangeMessageVisibility`; após 3 recebimentos, o SQS move a mensagem para a DLQ. Depois de corrigir a causa, o script [`src/scripts/redrive-dlq.sh`](src/scripts/redrive-dlq.sh) devolve as mensagens à fila de origem (ver [Reprocessar a DLQ](#reprocessar-a-dlq)).
- **Encerramento gracioso:** os serviços têm até 45s para terminar o que já aceitaram; o Compose espera até 60s (`stop_grace_period`) antes de forçar a parada.

## 🧠 Decisões e trade-offs

| Decisão | Motivo | Trade-off / alternativa |
|---|---|---|
| **Duas filas em cadeia** (`raw` → `processed`) | Separa validação/enriquecimento da agregação; cada etapa escala e falha de forma independente. | Mais componentes e uma latência a mais que um serviço único. |
| **Idempotência por transação condicional no DynamoDB** | Garante exatidão dos totais mesmo com entrega duplicada, sem coordenação externa. | Custo de uma transação por evento; exige a atualização reparável de `last_activity`. |
| **DynamoDB** (`events` + `developer_summary`) | Leitura por chave em tempo constante para a API; modelo simples. | Não serve para consultas analíticas amplas, por isso existe o data lake. |
| **Totais pré-agregados** na escrita | A leitura do resumo é O(1). | A média de review depende de contadores auxiliares (`review_time_total`, `review_event_count`). |
| **Retry por visibilidade + DLQ do SQS** | Backoff sem infraestrutura extra; nada se perde. | O reprocesso da DLQ é manual (script, sem automação); o backoff é aproximado pelo SQS. |
| **Data lake assíncrono e de melhor esforço** | Falha no lake não derruba o fluxo principal; o caminho analítico fica desacoplado. | Se a publicação falhar, o evento não chega ao lake até a reconciliação manual (`POST /lake/reconcile`). |
| **S3 em JSON Lines particionado por data, um objeto por evento** | Simples, legível e idempotente (chave = `event_id`). | Muitos arquivos pequenos; em produção, usar lotes/Firehose e Parquet. |
| **Métricas Prometheus + Grafana** | Padrão aberto, simples de executar local, dashboard e regras de alerta versionados. | Alertas só chegam a um receptor de demonstração (sem Slack ou e-mail reais); sem traces e sem agregação de logs (logs ficam em JSON no stdout). |
| **Consulta ao data lake pela API, sem Athena** | Permite explorar o lake na demo, sem expor credenciais ao navegador nem depender de serviços AWS fora do LocalStack gratuito. | A API lista e lê os objetos da partição um a um: só serve para volumes pequenos, por isso o período é limitado a 31 dias. Em produção, o mesmo endpoint consultaria o Athena sobre Parquet. |
| **Front-end com proxy nginx** | Sem CORS e sem expor a URL do backend ao navegador. | Mais um container; o front-end é opcional. |
| **LocalStack** | Ambiente reproduzível, sem conta AWS. | Diferenças pontuais em relação à AWS real (por exemplo, timing do SQS). |
| **C# em vez de Go** | Decisão da área. | Imagens .NET são maiores que binários Go. |

## 🔌 Uso: API e front-end

### API REST

Exposta pelo Aggregator em `http://localhost:5001`.

| Método | Rota | Descrição |
|---|---|---|
| GET | `/metrics/{developer_id}` | Eventos persistidos do desenvolvedor. |
| GET | `/metrics/{developer_id}/summary` | Totais de commits e PRs, média de review, eventos processados e última atividade. `404` se não houver dados. |
| GET | `/health` | Verifica a fila SQS e as tabelas DynamoDB (`503` se indisponível). |
| GET | `/lake/events?from=&to=&developer_id=&metric_type=` | Consulta o data lake: totais por métrica e os eventos mais recentes do período. Ver [Data lake](#-data-lake). |
| POST | `/lake/reconcile?from=&to=&dry_run=` | Republica no data lake os eventos do período que existem no DynamoDB, mas faltam no S3. Ver [Reconciliação](#reconciliação). |
| GET | `/metrics` | Métricas Prometheus do serviço. |

As rotas `/metrics/{developer_id}`, `/metrics/{developer_id}/summary` `/lake/events` e `/lake/reconcile` exigem o cabeçalho `X-Api-Key` (`401` sem ele). `/health` e `/metrics` ficam abertas, para sondas e para o Prometheus.

```bash
curl -H "X-Api-Key: dev-api-key" http://localhost:5001/metrics/jean-dev/summary
```

```json
{
  "developer_id": "jean-dev",
  "total_commits": 17,
  "total_pull_requests": 1,
  "avg_review_time_minutes": 30,
  "events_processed": 5,
  "last_activity": "2026-05-19T11:30:00Z"
}
```

### Front-end

Interface em React + Vite (`src/frontend`), servida por nginx em `http://localhost:3000`, com quatro abas:

- **Sobre:** aba inicial, estática, com a descrição do projeto, o fluxo dos dados, o mapa do portal, as tecnologias e os links para o README e para os requisitos do case.
- **Desenvolvedor:** busca um desenvolvedor (por exemplo, `jean-dev`) e mostra o resumo e a lista de eventos, com estados de carregamento, erro e "sem dados".
- **Data lake:** consulta os eventos do S3 por período, desenvolvedor e métrica, com totais por métrica e a lista dos eventos. Os dados de exemplo são de 2026-05-19; há um atalho na tela para preencher esse dia.
- **Observabilidade:** alertas ativos (lidos do Alertmanager a cada 15 s), links para Grafana, Jaeger, Prometheus e Alertmanager, e o dashboard do Grafana embutido (`GF_SECURITY_ALLOW_EMBEDDING`, acesso anônimo como Viewer). O nginx expõe `/alertmanager/*` apenas para leitura (GET). Os links e o iframe usam `localhost` no navegador, então fora do ambiente local seria preciso ajustar esses endereços.

O nginx encaminha `/api/*` ao Aggregator e injeta a `X-Api-Key`, de modo que a chave não vai para o navegador. Isso não autentica quem acessa o front-end; só protege a API contra acesso direto. As cores seguem a paleta do Itaú (variáveis CSS em `src/frontend/src/styles.css`); o logotipo não é usado.

Desenvolvimento local (Node 18+, com o Compose ativo): `cd src/frontend && npm install && npm run dev` (porta 5173).

## 📈 Observabilidade

Os três serviços expõem métricas Prometheus em `/metrics`. O Grafana (`http://localhost:3001`, leitura anônima como Viewer; login `admin` / `GRAFANA_ADMIN_PASSWORD` para editar) já traz o dashboard **Developer Metrics Pipeline**.

![Dashboard do Grafana](docs/images/grafana-dashboard.png)

| Métrica | Descrição |
|---|---|
| `processor_events_total{outcome}` | Eventos brutos tratados (sucesso/falha). |
| `processor_event_processing_seconds` | Histograma de duração do processamento. |
| `aggregator_events_total{outcome}` | `persisted`, `duplicate` ou `failure`. |
| `aggregator_datalake_publish_failures_total` | Falhas ao enviar eventos ao data lake. |
| `datalake_events_total{outcome}` | Objetos gravados no S3 ou falhas. |
| `sqs_queue_messages{queue}` | Mensagens em cada fila e DLQ (atualizado a cada 15s). |

Também há métricas HTTP da API e de runtime .NET. O painel "Mensagens em DLQs" fica vermelho a partir de uma mensagem, indicando eventos que precisam de investigação. Os logs permanecem em JSON no stdout de cada container.

### Alertas

As regras ficam em [`src/infra/observability/alerts.yml`](src/infra/observability/alerts.yml) e podem ser vistas em http://localhost:9090/alerts.

| Alerta | Condição | Severidade |
|---|---|---|
| `ServiceDown` | Serviço sem responder ao scrape por mais de 30s. | critical |
| `MessagesInDeadLetterQueue` | Qualquer DLQ com mensagens por mais de 1 minuto. | warning |
| `QueueBacklog` | Fila principal com mais de 100 mensagens por mais de 5 minutos. | warning |
| `AggregatorPersistenceFailures` | Falhas de persistência nos últimos 5 minutos. | warning |
| `DataLakeDeliveryFailures` | Falha ao publicar ou gravar no data lake nos últimos 5 minutos. | warning |

O Alertmanager ([`alertmanager.yml`](src/infra/observability/alertmanager.yml)) agrupa os alertas e os envia por webhook ao container `alert-receiver`, que apenas os registra nos logs (`docker compose logs alert-receiver`). Os alertas ativos aparecem em http://localhost:9093. Em produção, basta trocar o receptor por e-mail, Slack ou PagerDuty.

### Traces distribuídos

Os serviços exportam traces via OpenTelemetry (OTLP) para o Jaeger (`http://localhost:16686`). O contexto W3C (`traceparent`) viaja nos atributos das mensagens SQS, então um evento aparece como **um único trace** passando por `processor` → `aggregator` → `datalake` (spans `process raw-event`, `aggregate processed-event` e `write datalake-event`, com a tag `event_id`). Para achar um evento, busque no Jaeger pelo serviço `processor` e pela tag `event_id=<id>`. O teste de integração verifica que o trace atravessa os três serviços.

Eventos inseridos diretamente na fila (seed, redrive) não trazem contexto; o trace começa no Processor. Os pacotes OpenTelemetry estão alinhados na versão 1.21.0. A migração para .NET 10 removeu a restrição de compatibilidade com `System.Diagnostics.DiagnosticSource` 10 que havia exigido fixar a versão 1.12.0 no runtime .NET 9.

### Reprocessar a DLQ

Depois de corrigir a causa das falhas, devolva as mensagens da DLQ à fila de origem (por exemplo, `raw-events-dlq` para `raw-events`):

```bash
docker compose exec -T localstack bash /scripts/redrive-dlq.sh raw-events-dlq
```

O script aceita um segundo argumento com o máximo de mensagens (padrão 1000) e só remove a mensagem da DLQ depois que o reenvio foi aceito. Mensagens inválidas, como os eventos sem `value` do seed, voltam para a DLQ depois de 3 tentativas: o reprocesso só resolve falhas que já foram corrigidas.

## 💾 Data lake

Os eventos persistidos alimentam um data lake em S3 para análise histórica:

1. Depois de persistir um evento **novo**, o Aggregator o publica em `datalake-events` (com DLQ). A publicação é de melhor esforço: se falhar, só registra um aviso e incrementa `aggregator_datalake_publish_failures_total`. Duplicatas não são publicadas. Para desligar: `DataLake__Enabled=false`.
2. O serviço `DataLake` grava uma linha JSON em `s3://developer-metrics-datalake/events/dt=AAAA-MM-DD/{event_id}.jsonl`, particionando pela data do evento (UTC). A chave determinística torna o reprocessamento idempotente.

```bash
docker compose exec localstack awslocal s3 ls s3://developer-metrics-datalake/events/ --recursive
```

### Consulta

O Aggregator expõe `GET /lake/events`, usado pela aba **Data lake** do front-end:

| Parâmetro | Obrigatório | Descrição |
|---|---|---|
| `from`, `to` | sim | Período (`AAAA-MM-DD`, UTC, inclusivo), de no máximo 31 dias. |
| `developer_id` | não | Filtra por desenvolvedor. |
| `metric_type` | não | `commits`, `pull_requests` ou `review_time_minutes`. |

```bash
curl -H "X-Api-Key: dev-api-key" "http://localhost:5001/lake/events?from=2026-05-19&to=2026-05-19&developer_id=jean-dev&metric_type=commits"
```

A resposta traz `matched` (total de eventos), `totals` (contagem e soma por métrica) e `events` (os 200 mais recentes; `events_truncated` indica se houve corte; os totais sempre consideram todos os eventos encontrados). Parâmetros inválidos retornam `400` e falha de acesso ao S3 retorna `503`.

O serviço lê cada partição `dt=` do período e filtra em memória, o que basta para a demonstração. Para análise em escala, use Glue e Athena sobre Parquet.

Na AWS real, o AWS Glue catalogaria as partições e o Athena consultaria os dados.

### Reconciliação

Como a publicação para o lake é de melhor esforço, `POST /lake/reconcile?from=&to=&dry_run=` compara os eventos do DynamoDB com os objetos do S3 no período (até 31 dias) e republica os que faltam. A chave do objeto é determinística, então o reenvio é idempotente. Com `dry_run=true` apenas informa o que faltaria.

```bash
curl -X POST -H "X-Api-Key: dev-api-key" "http://localhost:5001/lake/reconcile?from=2026-05-19&to=2026-05-19&dry_run=true"
```

A resposta traz `events_in_database`, `events_in_lake`, `missing`, `republished` e `failed`. Retorna `409` se o data lake estiver desabilitado, `400` para parâmetros inválidos e `503` em falha de acesso. A varredura usa `Scan` no DynamoDB, adequada à demonstração; em escala, prefira um índice por data ou DynamoDB Streams.

## ✅ Testes e CI

```bash
dotnet test src/DeveloperMetricsPipeline.sln
```

Os 74 testes cobrem validação do contrato, regras de agregação, idempotência (inclusive reparo de `last_activity`), workers e falhas de filas, consultas paginadas ao DynamoDB, o data lake (escrita e leitura paginada no S3), a API key e a consulta a ele (filtros, totais, limites).

**Cobertura (.NET):** nas medições locais, 97,1% das linhas e aproximadamente 85% dos ramos (linhas: Processor 98,2%, Aggregator 97,0%, DataLake 95,7%). A meta do CI é **95% das linhas no total**, não de ramos nem por serviço. Os `Program.cs` (montagem da aplicação) continuam fora da medição; o teste de integração e os testes do front-end são separados e não entram nesse número. O CI publica o resumo e o `coverage.cobertura.xml`, e atualiza o badge a cada push bem-sucedido na `main`. Para medir localmente, use um diretório de resultados novo:

```bash
dotnet test src/DeveloperMetricsPipeline.sln --configuration Release --settings src/tests/coverage.runsettings --collect:"XPlat Code Coverage" --results-directory coverage-nova
python src/tests/coverage_summary.py coverage-nova --min-line 95
```

O front-end tem 12 testes (Vitest + Testing Library) para o cliente da API e as abas "Sobre", "Data lake" e "Observabilidade". Exigem Node 18+:

```bash
cd src/frontend && npm install && npm test
```

O **teste de integração** exercita o fluxo real (SQS → Processor → Aggregator → DynamoDB → API → S3), duplicatas com conteúdo diferente, as DLQs e o reprocesso de uma mensagem pela DLQ. Suba uma stack limpa e execute:

```bash
docker compose up --build -d
python src/tests/integration_pipeline.py
```

Não use uma stack com dados que deseje preservar.

O workflow `.github/workflows/ci.yml` (check `build-test`) roda em pull requests para `main` e em pushes: testes .NET com cobertura (mínimo de 95% de linhas), testes do front-end, validação do Terraform, validação do Compose, build das imagens, subida da stack e teste de integração. A branch `main` é protegida: exige pull request e o check `build-test`, e bloqueia force push e exclusão.

## 🔧 Configuração

Os valores padrão ficam nos `appsettings.json`; o Compose os sobrescreve por variáveis de ambiente.

| Variável | Serviço | Descrição |
|---|---|---|
| `AWS__ServiceURL` | todos | Endpoint do LocalStack. |
| `QueueSettings__*QueueName` | todos | Nomes das filas. |
| `WorkerSettings__Count` | Processor | Workers concorrentes (padrão 4). |
| `DatabaseSettings__*TableName` | Aggregator | Nomes das tabelas. |
| `DataLake__Enabled` | Aggregator | Liga/desliga a publicação para o data lake. |
| `DataLakeSettings__BucketName` | DataLake, Aggregator | Bucket de destino (escrita) e de consulta (leitura). |
| `Auth__ApiKey` | Aggregator | Chave exigida no cabeçalho `X-Api-Key`. Se vazia, a API fica aberta. |
| `API_KEY` | Compose | Define a chave para o Aggregator e para o nginx (padrão `dev-api-key`). |
| `GRAFANA_ADMIN_PASSWORD` | Compose | Senha do usuário `admin` do Grafana (padrão `admin`). |
| `OTEL_SERVICE_NAME`, `OTEL_EXPORTER_OTLP_ENDPOINT` | Processor, Aggregator, DataLake | Nome do serviço e endpoint OTLP (Jaeger) dos traces. |

Os padrões são só para desenvolvimento local; defina `API_KEY` e `GRAFANA_ADMIN_PASSWORD` no ambiente (ou num `.env`) para outros usos.

## 🏭 Possível implantação em produção

Este é um **roteiro proposto, não validado em uma conta AWS real**. O Compose, o LocalStack e suas credenciais, senhas, acesso anônimo ao Grafana e webhook são apenas para demonstração; não representam uma configuração pronta para produção. Antes de qualquer implantação:

1. **Planejamento:** definir conta, região, ambientes isolados, responsáveis, requisitos de disponibilidade, retenção, privacidade, conformidade e orçamento; estimar custos de SQS, DynamoDB, S3, rede e computação.
2. **Infraestrutura:** revisar e ampliar o Terraform. Ele provisiona apenas filas/DLQs, tabelas e bucket; ainda faltam computação, rede, IAM e gerenciamento de chaves. Configurar estado remoto com criptografia, controle de acesso e bloqueio concorrente, revisar o plano e aplicar inicialmente em homologação.
3. **Identidade e rede:** usar roles IAM de menor privilégio para cada serviço, gerenciar segredos em um serviço apropriado e habilitar TLS, rede privada e proteção dos endpoints. Substituir a API key compartilhada por autenticação e autorização adequadas; o proxy do front-end não autentica usuários. Proteger também Swagger, métricas e ferramentas de observabilidade.
4. **Serviços:** escolher registry e orquestrador, publicar imagens versionadas e configurar escalabilidade e probes. Os `appsettings.json` do Processor e Aggregator apontam para LocalStack: ajustar a configuração efetiva `AWS:ServiceURL` para não usar esse endpoint, definir a região e usar credenciais temporárias por role. Validar também a configuração dos clientes S3 e das URLs do front-end no ambiente escolhido.
5. **Operação:** configurar coleta segura de logs, métricas e traces, alertas para uma equipe real, backups e testes de restauração, políticas de retenção e procedimentos para DLQs e reconciliação do data lake. Avaliar o custo e as limitações das consultas atuais em escala.
6. **Liberação:** corrigir ou mitigar vulnerabilidades conhecidas, incluindo o aviso do exportador OTLP, e executar testes de integração, carga, segurança e recuperação em homologação. Planejar implantação gradual, monitoramento e rollback antes de liberar o tráfego.

## 📁 Estrutura do repositório

```text
src/
  services/
    Processor/    # validação e enriquecimento
    Aggregator/   # idempotência, agregação, API, consulta ao data lake e métricas
    DataLake/     # exportação para S3
  frontend/       # React + Vite + nginx
  infra/          # LocalStack (init-aws.sh), Terraform e observabilidade (Prometheus, Grafana, Jaeger)
  scripts/        # seed de eventos e redrive de DLQ
  tests/          # testes unitários (.NET) e de integração (Python)
docs/             # imagens da demonstração e script que as gera
```

Cada serviço segue a mesma organização: `Internal/Domain` (modelo e regras), `Internal/Application` (casos de uso e abstrações) e `Internal/Infrastructure` (SQS, DynamoDB, S3).

Para regenerar os GIFs: `pip install playwright pillow && python -m playwright install chromium && python docs/demo/capture.py` (com a stack no ar; aceita escolher demos, por exemplo `portal-observability`, que para e reinicia o Processor). O GIF do fluxo (`python docs/demo/capture.py flow`) não precisa da stack no ar.

### Infraestrutura como código (Terraform)

Além do `init-aws.sh` (usado pelo Compose), a mesma infraestrutura está descrita em Terraform em [`src/infra/terraform`](src/infra/terraform): as 3 filas com suas DLQs e a política de redrive (`maxReceiveCount = 3`), o bucket do data lake (versionamento, criptografia e bloqueio de acesso público) e as tabelas `events` e `developer_summary` (com recuperação point-in-time).

```bash
cd src/infra/terraform
terraform init
# Contra o LocalStack (com a stack no ar):
terraform apply -var use_localstack=true
```

Como o Compose já cria esses recursos via `init-aws.sh`, o `apply` contra o mesmo LocalStack falharia por nomes duplicados; use uma instância separada ou `docker compose down -v` antes. O CI executa `terraform fmt -check` e `terraform validate`. Embora o provider possa ser configurado para AWS real, isso não foi validado neste projeto e pode gerar custos. O estado é local (sem backend remoto) e não há IAM, KMS nem rede, pois o escopo é a infraestrutura de dados; veja o [roteiro de produção](#-possível-implantação-em-produção).

## 🚧 Limitações e próximos passos

- Se a publicação para o data lake falhar, a reconciliação é manual (`POST /lake/reconcile`), não automática.
- A consulta ao data lake lê objeto por objeto e filtra em memória (período máximo de 31 dias); em escala, deve passar a usar Athena sobre Parquet.
- O reprocesso da DLQ é manual; um redrive automático (ou o `StartMessageMoveTask` do SQS na AWS real) seria um próximo passo.
- Um objeto por evento no S3 não escala para grandes volumes; usar lotes (Firehose) e Parquet, com Glue e Athena.
- Sem agregação de logs; os traces cobrem os saltos entre serviços, mas não as chamadas ao DynamoDB e ao S3 (sem instrumentação do AWS SDK).
- Autenticação por API key única e compartilhada, sem usuários, papéis nem rotação; em produção, usar OIDC/JWT e TLS.
- Alertas notificam apenas um receptor de demonstração (webhook que registra em log); não há Slack, e-mail ou PagerDuty configurados.

## 🤖 Uso de IA no desenvolvimento

Este projeto foi desenvolvido com o apoio de um assistente de IA (GitHub Copilot, no VS Code e na linha de comando). A IA foi uma ferramenta de produtividade; as decisões e a responsabilidade pelo resultado são do autor.

**Onde a IA ajudou**

- Auditoria do projeto contra os requisitos do case e levantamento das lacunas.
- Implementação de código (C#, React, scripts), testes unitários e de integração, Docker Compose, CI e Terraform.
- Migração dos serviços e dos testes para .NET 10 LTS, incluindo atualização das imagens Docker, do CI e dos pacotes OpenTelemetry.
- Redação e revisão da documentação, e o script que gera os GIFs da demonstração.

**Como o uso foi controlado**

- **Decisões do autor:** a escolha do C# (por acordo com a área), as prioridades e o escopo (por exemplo, o vídeo ficou para depois) foram definidos pelo autor.
- **Mudanças pequenas e revisáveis:** cada melhoria virou um pull request, aprovado e integrado pelo autor. A `main` é protegida e exige o check `build-test`.
- **Validação por execução:** as mudanças foram testadas na stack local, com testes automatizados e o teste de integração, e não apenas lidas.
- **Verificação independente:** o CI roda os mesmos testes em um ambiente limpo a cada push.

**Cuidados e limites**

- A saída da IA foi tratada como proposta: pode conter erros ou suposições que só a execução revela. Vários ajustes vieram de falhas reais encontradas nos testes.
- Nenhuma credencial é usada ou versionada; as chaves e senhas do ambiente local são valores de demonstração (ver [Configuração](#-configuração)).
- O código gerado deve ser lido e entendido antes de ser mantido; as decisões e os trade-offs estão registrados em [Decisões e trade-offs](#-decisões-e-trade-offs).
