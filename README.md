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

## Testes e CI

Execute os testes localmente:

```bash
dotnet test src/DeveloperMetricsPipeline.sln
```

O workflow **CI** em `.github/workflows/ci.yml` roda em pull requests para `main` e em pushes para qualquer branch; ele executa os testes .NET e valida/builda os serviços Docker.

Para proteger `main` nas configurações do GitHub, exija pull request e o check `build-test`, bloqueie force pushes e exclusão da branch. Se houver outro colaborador disponível, também é recomendável exigir pelo menos uma aprovação de review.

## Configuração

Os valores padrão estão nos `appsettings.json`. Docker Compose sobrescreve os endpoints do LocalStack, nomes de filas e quantidade de workers com variáveis de ambiente. O Processor permite configurar `WorkerSettings__Count`.
