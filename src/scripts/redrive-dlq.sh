#!/bin/bash
# Reenvia as mensagens de uma DLQ para a fila de origem (ex.: raw-events-dlq -> raw-events).
# Uso (dentro do LocalStack): redrive-dlq.sh <nome-da-dlq> [maximo-de-mensagens]
# Corrija a causa da falha antes: mensagens inválidas voltam para a DLQ após 3 tentativas.
set -euo pipefail

dlq="${1:?Informe o nome da DLQ, por exemplo: raw-events-dlq}"
limit="${2:-1000}"

if [[ "$dlq" != *-dlq ]]; then
    echo "O nome da DLQ deve terminar em '-dlq': $dlq" >&2
    exit 1
fi

target="${dlq%-dlq}"
base_url="http://localstack:4566/000000000000"
moved=0

while [ "$moved" -lt "$limit" ]; do
    message=$(awslocal sqs receive-message \
        --queue-url "$base_url/$dlq" \
        --max-number-of-messages 1 \
        --visibility-timeout 60 \
        --wait-time-seconds 0 \
        --query 'Messages[0].[ReceiptHandle,Body]' \
        --output text)

    if [ -z "$message" ] || [ "$message" = "None" ]; then
        break
    fi

    IFS=$'\t' read -r receipt_handle body <<< "$message"

    # Só remove da DLQ depois que o reenvio foi aceito, para não perder a mensagem.
    awslocal sqs send-message --queue-url "$base_url/$target" --message-body "$body" > /dev/null
    awslocal sqs delete-message --queue-url "$base_url/$dlq" --receipt-handle "$receipt_handle"
    moved=$((moved + 1))
done

echo "Reenviadas $moved mensagem(ns) de $dlq para $target."
