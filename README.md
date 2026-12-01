# Developer Metrics Pipeline

Pipeline de métricas de produtividade desenvolvido em **C# / .NET 9**. O Processor valida eventos recebidos no SQS e publica os válidos em `processed-events`; o Aggregator consome essa fila, persiste os eventos e os totais no DynamoDB e oferece uma API REST.

## Arquitetura

```text
LocalStack SQS (raw-events)
  -> Processor (validação, enriquecimento e retry)
  -> LocalStack SQS (processed-events)
  -> Aggregator (idempotência e agregação)
  -> LocalStack DynamoDB (events, developer_summary)
  -> API REST
```

Eventos com falha permanecem na fila para novas tentativas com backoff exponencial. As políticas SQS redirecionam mensagens após três recebimentos para `raw-events-dlq` ou `processed-events-dlq`. A gravação do evento e a atualização dos totais usam uma transação DynamoDB; o `event_id` impede que uma entrega duplicada altere os totais novamente.

O campo numérico `value` é obrigatório nas mensagens de ambas as filas; zero é válido, mas a ausência do campo é rejeitada.

A atualização de `last_activity` ocorre depois da transação. Se ela falhar, a mensagem é repetida e o Aggregator usa o evento já persistido para recuperar a data, mesmo que a mensagem duplicada contenha dados diferentes.

O código de cada serviço está separado por responsabilidades: `Internal/Domain` contém o modelo e as regras de domínio; `Internal/Application` contém os casos de uso e as abstrações de repositório; `Internal/Infrastructure/Queue` implementa o consumo de SQS; e o Aggregator implementa o acesso ao DynamoDB em `Internal/Infrastructure/Persistence`. `Program.cs` configura a injeção de dependências e os endpoints HTTP.

## Pré-requisitos e execução

- Docker Desktop com Docker Compose
- .NET 9 SDK (para desenvolvimento e execução local dos testes)

Na raiz do repositório, execute:

```bash
docker compose up --build
```

O LocalStack provisiona as filas e tabelas e envia 20 mensagens de exemplo, incluindo eventos inválidos e duplicados. Os serviços ficam na rede do Compose e leem endpoints, filas e quantidade de workers das configurações/variáveis de ambiente.

Para encerrar, use `Ctrl+C`. O Processor conclui o trabalho já recebido antes de parar; o Aggregator termina o lote em processamento. Para limpar os containers e a rede do Compose:

```bash
docker compose down
```

Os serviços têm até 45 segundos para encerrar o processamento aceito; o Compose aguarda até 60 segundos antes de forçar o encerramento. Se as dependências não responderem dentro desse prazo, o SQS poderá entregar novamente as mensagens não confirmadas.

## API

A API é exposta pelo Aggregator em `http://localhost:5001`.

- `GET /metrics/{developer_id}` — eventos persistidos para o desenvolvedor.
- `GET /metrics/{developer_id}/summary` — totais de commits e pull requests, média de review, quantidade de eventos e última atividade.
- `GET /health` — verifica acesso à fila SQS e às tabelas DynamoDB.
- Swagger UI: `http://localhost:5001/swagger`.

Exemplo:

```bash
curl http://localhost:5001/metrics/jean-dev/summary
```

## Observabilidade

Os três serviços expõem métricas Prometheus em `/metrics` (porta 8080 do container). O Compose sobe Prometheus e Grafana com dashboard provisionado:

- Grafana: `http://localhost:3001` (acesso anônimo, apenas para ambiente local) — dashboard "Developer Metrics Pipeline".
- Prometheus: `http://localhost:9090`.

Métricas principais: `processor_events_total{outcome}`, `processor_event_processing_seconds`, `aggregator_events_total{outcome=persisted|duplicate|failure}`, `aggregator_datalake_publish_failures_total`, `datalake_events_total{outcome}`, `sqs_queue_messages{queue}` (inclui as DLQs, lido a cada 15s pelo Aggregator), além de métricas HTTP da API e de runtime .NET. O dashboard mostra serviços no ar, mensagens em DLQs, vazão por serviço, filas, latência do Processor e da API. Os logs continuam em JSON no stdout de cada container.

## Data lake (opcional)

Além do caminho operacional (DynamoDB), os eventos persistidos alimentam um data lake em S3 para análise histórica:

1. Depois de persistir um evento **novo**, o Aggregator o publica na fila `datalake-events` (com DLQ `datalake-events-dlq`). A publicação é de melhor esforço: se falhar, apenas registra um aviso e o fluxo principal segue. Duplicatas não são publicadas. Para desligar, use `DataLake__Enabled=false`.
2. O serviço `DataLake` consome a fila e grava uma linha JSON em `s3://developer-metrics-datalake/events/dt=AAAA-MM-DD/{event_id}.jsonl`, particionando pela data do evento (UTC). Como a chave é o `event_id`, reprocessar um evento sobrescreve o mesmo objeto, sem duplicar. Falhas têm retry com backoff e, após 3 tentativas, vão para a DLQ.

Para listar os objetos no LocalStack:

```bash
docker compose exec localstack awslocal s3 ls s3://developer-metrics-datalake/events/ --recursive
```

Limitação conhecida: se a publicação falhar, aquele evento não chega ao lake (não há reconciliação automática). Em produção, o catálogo seria o AWS Glue e as consultas seriam feitas com o Athena sobre essas partições; também seria preferível Parquet e arquivos em lote em vez de um objeto por evento.

## Front-end

Interface opcional em React + Vite (`src/frontend`), servida por nginx em `http://localhost:3000` quando o Compose está em execução. Ela busca um desenvolvedor (ex.: `jean-dev`) e mostra o resumo e a lista de eventos. O nginx encaminha `/api/*` ao Aggregator, então não há CORS. As cores seguem a identidade visual do Itaú e são variáveis CSS em `src/frontend/src/styles.css`; o logotipo não é usado.

Para desenvolvimento local (Node 18+), com o Compose ativo: `cd src/frontend && npm install && npm run dev` (porta 5173).

## Testes e CI

Execute os testes localmente:

```bash
dotnet test src/DeveloperMetricsPipeline.sln
```

Para executar o teste integrado, suba uma stack limpa com `docker compose up --build -d` e execute `python src/tests/integration_pipeline.py`. Ele publica mensagens de teste e aguarda a agregação, duplicatas e ambas as DLQs. Requer Python 3 e Docker Compose; não use uma stack com dados que deseje preservar.

O workflow **CI** em `.github/workflows/ci.yml` roda em pull requests para `main` e em pushes para qualquer branch; ele executa os testes .NET, valida e constrói as imagens Docker e testa o fluxo com LocalStack.

Para proteger `main` nas configurações do GitHub, exija pull request e o check `build-test`, bloqueie force pushes e exclusão da branch. Se houver outro colaborador disponível, também é recomendável exigir pelo menos uma aprovação de review.

## Configuração

Os valores padrão estão nos `appsettings.json`. Docker Compose sobrescreve os endpoints do LocalStack, nomes de filas e quantidade de workers com variáveis de ambiente. O Processor permite configurar `WorkerSettings__Count`.
