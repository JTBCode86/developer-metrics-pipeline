# Developer Metrics Pipeline

[![CI](https://github.com/JTBCode86/developer-metrics-pipeline/actions/workflows/ci.yml/badge.svg)](https://github.com/JTBCode86/developer-metrics-pipeline/actions/workflows/ci.yml)
![.NET 9](https://img.shields.io/badge/.NET-9-512BD4)
![Docker Compose](https://img.shields.io/badge/Docker-Compose-2496ED)

Pipeline orientado a eventos que coleta, valida, agrega e expõe métricas de produtividade de desenvolvedores (commits, pull requests e tempo de review). Escrito em **C# / .NET 9** e executado localmente com **Docker Compose** e **LocalStack** (SQS, DynamoDB e S3).

> **Requisitos do case:** [src/case-entrevista-desenvolvedor-pleno.md](src/case-entrevista-desenvolvedor-pleno.md)
>
> **Nota:** o case sugere Go; este projeto foi implementado em C# por acordo com a área.

## Sumário

1. [Visão geral](#visão-geral)
2. [Demonstração](#demonstração)
3. [Início rápido](#início-rápido)
4. [Arquitetura](#arquitetura)
5. [Decisões e trade-offs](#decisões-e-trade-offs)
6. [Uso: API e front-end](#uso-api-e-front-end)
7. [Observabilidade](#observabilidade)
8. [Data lake](#data-lake)
9. [Testes e CI](#testes-e-ci)
10. [Configuração](#configuração)
11. [Estrutura do repositório](#estrutura-do-repositório)
12. [Limitações e próximos passos](#limitações-e-próximos-passos)

## Visão geral

Os requisitos do desafio estão descritos em [src/case-entrevista-desenvolvedor-pleno.md](src/case-entrevista-desenvolvedor-pleno.md). O pipeline recebe eventos brutos em uma fila, valida e enriquece cada um, agrega os totais por desenvolvedor e os disponibiliza por API REST e por uma interface web. Os eventos também alimentam um data lake para análise histórica.

### Funcionalidades

- Ingestão por SQS, com validação do contrato e enriquecimento dos eventos.
- Processamento concorrente (workers configuráveis) com retry e backoff exponencial.
- Dead-letter queues (DLQ) para mensagens que falham repetidamente.
- Idempotência por `event_id`: entregas duplicadas não alteram os totais.
- Agregação por desenvolvedor no DynamoDB e API REST (Swagger).
- Encerramento gracioso: o trabalho já aceito é concluído antes de parar.
- Data lake em S3 com consulta por período, desenvolvedor e métrica (API e front-end), além de front-end React e observabilidade com Prometheus e Grafana.
- CI com testes unitários e teste de integração ponta a ponta; `main` protegida.

## Demonstração

**Usabilidade: consulta no front-end**

![Demonstração do front-end](docs/images/frontend-demo.gif)

**Consulta ao data lake: filtros por período, desenvolvedor e métrica sobre os eventos gravados no S3**

![Demonstração da consulta ao data lake](docs/images/datalake-demo.gif)

**Observabilidade: dashboard do Grafana durante uma carga de eventos** (acelerado; os eventos inválidos aparecem nas DLQs)

![Demonstração do dashboard de observabilidade](docs/images/observability-demo.gif)

## Início rápido

Pré-requisitos: Docker Desktop com Docker Compose. O .NET 9 SDK e o Python 3 só são necessários para rodar testes localmente.

```bash
docker compose up --build
```

O LocalStack cria filas, DLQs, tabelas e bucket e carrega 20 mensagens de exemplo (inclui eventos inválidos e duplicados).

| Serviço | URL |
|---|---|
| Front-end | http://localhost:3000 |
| API / Swagger | http://localhost:5001 / http://localhost:5001/swagger |
| Grafana | http://localhost:3001 |
| Prometheus | http://localhost:9090 |

Para encerrar e limpar containers e rede:

```bash
docker compose down
```

## Arquitetura

```mermaid
flowchart LR
    SEED["Seed / produtores"] -->|eventos brutos| RAW[("SQS raw-events")]
    RAW --> PROC["Processor<br/>valida e enriquece"]
    PROC -->|eventos válidos| PRCQ[("SQS processed-events")]
    RAW -. "3 falhas" .-> RAWDLQ[("raw-events-dlq")]
    PRCQ --> AGG["Aggregator<br/>idempotência e agregação"]
    PRCQ -. "3 falhas" .-> PRCDLQ[("processed-events-dlq")]
    AGG -->|transação| DDB[("DynamoDB<br/>events + developer_summary")]
    AGG -->|"evento novo (melhor esforço)"| LAKEQ[("SQS datalake-events")]
    LAKEQ --> LAKE["DataLake worker"]
    LAKE --> S3[("S3<br/>events/dt=AAAA-MM-DD/")]
    S3 -. "leitura (GET /lake/events)" .-> AGG
    LAKEQ -. "3 falhas" .-> LAKEDLQ[("datalake-events-dlq")]
    AGG --> API["API REST /metrics"]
    UI["Front-end React + nginx"] -->|/api| API
    PROM["Prometheus"] -. scrape /metrics .-> PROC
    PROM -.-> AGG
    PROM -.-> LAKE
    GRAF["Grafana"] --> PROM
```

### Componentes

| Componente | Responsabilidade | Porta local |
|---|---|---|
| **Processor** | Consome `raw-events`, valida o contrato, enriquece (`processed_at`, `processor_id`) e publica em `processed-events`. | 5000 |
| **Aggregator** | Consome `processed-events`, persiste evento e totais de forma idempotente e serve a API (inclusive a consulta ao data lake). | 5001 |
| **DataLake** | Consome `datalake-events` e grava um objeto por evento no S3. | – |
| **Front-end** | Interface de consulta com duas abas, Desenvolvedor e Data lake (React + Vite, servida por nginx com proxy para a API). | 3000 |
| **Prometheus / Grafana** | Coleta de métricas e dashboard provisionado. | 9090 / 3001 |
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
- **Retry e DLQ:** falhas reagendam a mensagem com backoff exponencial (5s, 10s, 20s... até 300s) via `ChangeMessageVisibility`; após 3 recebimentos, o SQS move a mensagem para a DLQ.
- **Encerramento gracioso:** os serviços têm até 45s para terminar o que já aceitaram; o Compose espera até 60s (`stop_grace_period`) antes de forçar a parada.

## Decisões e trade-offs

| Decisão | Motivo | Trade-off / alternativa |
|---|---|---|
| **Duas filas em cadeia** (`raw` → `processed`) | Separa validação/enriquecimento da agregação; cada etapa escala e falha de forma independente. | Mais componentes e uma latência a mais que um serviço único. |
| **Idempotência por transação condicional no DynamoDB** | Garante exatidão dos totais mesmo com entrega duplicada, sem coordenação externa. | Custo de uma transação por evento; exige a atualização reparável de `last_activity`. |
| **DynamoDB** (`events` + `developer_summary`) | Leitura por chave em tempo constante para a API; modelo simples. | Não serve para consultas analíticas amplas, por isso existe o data lake. |
| **Totais pré-agregados** na escrita | A leitura do resumo é O(1). | A média de review depende de contadores auxiliares (`review_time_total`, `review_event_count`). |
| **Retry por visibilidade + DLQ do SQS** | Backoff sem infraestrutura extra; nada se perde. | A DLQ exige reprocesso manual; o backoff é aproximado pelo SQS. |
| **Data lake assíncrono e de melhor esforço** | Falha no lake não derruba o fluxo principal; o caminho analítico fica desacoplado. | Se a publicação falhar, o evento não chega ao lake (sem reconciliação automática). |
| **S3 em JSON Lines particionado por data, um objeto por evento** | Simples, legível e idempotente (chave = `event_id`). | Muitos arquivos pequenos; em produção, usar lotes/Firehose e Parquet. |
| **Métricas Prometheus + Grafana** | Padrão aberto, simples de executar local, dashboard versionado. | Sem traces e sem agregação de logs (logs ficam em JSON no stdout). |
| **Consulta ao data lake pela API, sem Athena** | Permite explorar o lake na demo, sem expor credenciais ao navegador nem depender de serviços AWS fora do LocalStack gratuito. | A API lista e lê os objetos da partição um a um: só serve para volumes pequenos, por isso o período é limitado a 31 dias. Em produção, o mesmo endpoint consultaria o Athena sobre Parquet. |
| **Front-end com proxy nginx** | Sem CORS e sem expor a URL do backend ao navegador. | Mais um container; o front-end é opcional. |
| **LocalStack** | Ambiente reproduzível, sem conta AWS. | Diferenças pontuais em relação à AWS real (por exemplo, timing do SQS). |
| **C# em vez de Go** | Decisão da área. | Imagens .NET são maiores que binários Go. |

## Uso: API e front-end

### API REST

Exposta pelo Aggregator em `http://localhost:5001`.

| Método | Rota | Descrição |
|---|---|---|
| GET | `/metrics/{developer_id}` | Eventos persistidos do desenvolvedor. |
| GET | `/metrics/{developer_id}/summary` | Totais de commits e PRs, média de review, eventos processados e última atividade. `404` se não houver dados. |
| GET | `/health` | Verifica a fila SQS e as tabelas DynamoDB (`503` se indisponível). |
| GET | `/lake/events?from=&to=&developer_id=&metric_type=` | Consulta o data lake: totais por métrica e os eventos mais recentes do período. Ver [Data lake](#data-lake). |
| GET | `/metrics` | Métricas Prometheus do serviço. |

```bash
curl http://localhost:5001/metrics/jean-dev/summary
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

Interface em React + Vite (`src/frontend`), servida por nginx em `http://localhost:3000`, com duas abas:

- **Desenvolvedor:** busca um desenvolvedor (por exemplo, `jean-dev`) e mostra o resumo e a lista de eventos, com estados de carregamento, erro e "sem dados".
- **Data lake:** consulta os eventos do S3 por período, desenvolvedor e métrica, com totais por métrica e a lista dos eventos. Os dados de exemplo são de 2026-05-19; há um atalho na tela para preencher esse dia.

O nginx encaminha `/api/*` ao Aggregator. As cores seguem a paleta do Itaú (variáveis CSS em `src/frontend/src/styles.css`); o logotipo não é usado.

Desenvolvimento local (Node 18+, com o Compose ativo): `cd src/frontend && npm install && npm run dev` (porta 5173).

## Observabilidade

Os três serviços expõem métricas Prometheus em `/metrics`. O Grafana (`http://localhost:3001`, acesso anônimo apenas para uso local) já traz o dashboard **Developer Metrics Pipeline**.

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

## Data lake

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
curl "http://localhost:5001/lake/events?from=2026-05-19&to=2026-05-19&developer_id=jean-dev&metric_type=commits"
```

A resposta traz `matched` (total de eventos), `totals` (contagem e soma por métrica) e `events` (os 200 mais recentes; `events_truncated` indica se houve corte; os totais sempre consideram todos os eventos encontrados). Parâmetros inválidos retornam `400` e falha de acesso ao S3 retorna `503`.

O serviço lê cada partição `dt=` do período e filtra em memória, o que basta para a demonstração. Para análise em escala, use Glue e Athena sobre Parquet.

Na AWS real, o AWS Glue catalogaria as partições e o Athena consultaria os dados.

## Testes e CI

```bash
dotnet test src/DeveloperMetricsPipeline.sln
```

Os 37 testes cobrem validação do contrato, regras de agregação, idempotência (inclusive reparo de `last_activity`), encerramento gracioso dos workers, o data lake e a consulta a ele (filtros, totais, limites).

O **teste de integração** exercita o fluxo real (SQS → Processor → Aggregator → DynamoDB → API → S3), duplicatas com conteúdo diferente e as DLQs. Suba uma stack limpa e execute:

```bash
docker compose up --build -d
python src/tests/integration_pipeline.py
```

Não use uma stack com dados que deseje preservar.

O workflow `.github/workflows/ci.yml` (check `build-test`) roda em pull requests para `main` e em pushes: testes .NET, validação do Compose, build das imagens, subida da stack e teste de integração. A branch `main` é protegida: exige pull request e o check `build-test`, e bloqueia force push e exclusão.

## Configuração

Os valores padrão ficam nos `appsettings.json`; o Compose os sobrescreve por variáveis de ambiente.

| Variável | Serviço | Descrição |
|---|---|---|
| `AWS__ServiceURL` | todos | Endpoint do LocalStack. |
| `QueueSettings__*QueueName` | todos | Nomes das filas. |
| `WorkerSettings__Count` | Processor | Workers concorrentes (padrão 4). |
| `DatabaseSettings__*TableName` | Aggregator | Nomes das tabelas. |
| `DataLake__Enabled` | Aggregator | Liga/desliga a publicação para o data lake. |
| `DataLakeSettings__BucketName` | DataLake, Aggregator | Bucket de destino (escrita) e de consulta (leitura). |

## Estrutura do repositório

```text
src/
  services/
    Processor/    # validação e enriquecimento
    Aggregator/   # idempotência, agregação, API, consulta ao data lake e métricas
    DataLake/     # exportação para S3
  frontend/       # React + Vite + nginx
  infra/          # LocalStack (init-aws.sh) e observabilidade (Prometheus, Grafana)
  scripts/        # seed de eventos
  tests/          # testes unitários (.NET) e de integração (Python)
docs/             # imagens da demonstração e script que as gera
```

Cada serviço segue a mesma organização: `Internal/Domain` (modelo e regras), `Internal/Application` (casos de uso e abstrações) e `Internal/Infrastructure` (SQS, DynamoDB, S3).

Para regenerar os GIFs: `pip install playwright pillow && python -m playwright install chromium && python docs/demo/capture.py` (com a stack no ar).

## Limitações e próximos passos

- Se a publicação para o data lake falhar, não há reconciliação automática do evento.
- A consulta ao data lake lê objeto por objeto e filtra em memória (período máximo de 31 dias); em escala, deve passar a usar Athena sobre Parquet.
- DLQs exigem reprocesso manual; um job de redrive seria um próximo passo.
- Um objeto por evento no S3 não escala para grandes volumes; usar lotes (Firehose) e Parquet, com Glue e Athena.
- Sem autenticação na API e sem traces distribuídos (OpenTelemetry) nem agregação de logs.
- Alertas (por exemplo, DLQ acima de zero) ainda não estão configurados no Prometheus.
