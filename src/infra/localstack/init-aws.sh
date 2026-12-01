#!/bin/bash
set -euo pipefail

echo "########### Inicializando Infraestrutura Local AWS (LocalStack) ###########"

# 1. Criar Filas SQS e suas respectivas DLQs
echo "-> Criando fila: raw-events-dlq"
awslocal sqs create-queue --queue-name raw-events-dlq

echo "-> Criando fila: raw-events (com Redrive Policy para DLQ)"
awslocal sqs create-queue --queue-name raw-events \
  --attributes '{"RedrivePolicy": "{\"deadLetterTargetArn\":\"arn:aws:sqs:us-east-1:000000000000:raw-events-dlq\",\"maxReceiveCount\":\"3\"}"}'

echo "-> Criando fila: processed-events-dlq"
awslocal sqs create-queue --queue-name processed-events-dlq

echo "-> Criando fila: processed-events (com Redrive Policy para DLQ)"
awslocal sqs create-queue --queue-name processed-events \
  --attributes '{"RedrivePolicy": "{\"deadLetterTargetArn\":\"arn:aws:sqs:us-east-1:000000000000:processed-events-dlq\",\"maxReceiveCount\":\"3\"}"}'

echo "-> Criando fila: datalake-events-dlq"
awslocal sqs create-queue --queue-name datalake-events-dlq

echo "-> Criando fila: datalake-events (com Redrive Policy para DLQ)"
awslocal sqs create-queue --queue-name datalake-events \
  --attributes '{"RedrivePolicy": "{\"deadLetterTargetArn\":\"arn:aws:sqs:us-east-1:000000000000:datalake-events-dlq\",\"maxReceiveCount\":\"3\"}"}'

echo "-> Criando bucket S3: developer-metrics-datalake"
awslocal s3 mb s3://developer-metrics-datalake

# 2. Criar Tabelas no DynamoDB
echo "-> Criando tabela DynamoDB: events"
if ! awslocal dynamodb describe-table --table-name events >/dev/null 2>&1; then
  awslocal dynamodb create-table \
    --table-name events \
    --attribute-definitions AttributeName=event_id,AttributeType=S \
    --key-schema AttributeName=event_id,KeyType=HASH \
    --billing-mode PAY_PER_REQUEST
fi

echo "-> Criando tabela DynamoDB: developer_summary"
if ! awslocal dynamodb describe-table --table-name developer_summary >/dev/null 2>&1; then
  awslocal dynamodb create-table \
    --table-name developer_summary \
    --attribute-definitions AttributeName=developer_id,AttributeType=S \
    --key-schema AttributeName=developer_id,KeyType=HASH \
    --billing-mode PAY_PER_REQUEST
fi

awslocal dynamodb wait table-exists --table-name events
awslocal dynamodb wait table-exists --table-name developer_summary

echo "########### Infraestrutura AWS provisionada com sucesso! ###########"
echo "########### Carregar seed! ###########"
bash /scripts/seed.sh
echo "########### seed carregado com sucesso! ###########"