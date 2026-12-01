variable "region" {
  description = "Região AWS."
  type        = string
  default     = "us-east-1"
}

variable "use_localstack" {
  description = "Aponta o provider para o LocalStack em vez da AWS real."
  type        = bool
  default     = false
}

variable "localstack_endpoint" {
  description = "Endpoint do LocalStack, usado quando use_localstack = true."
  type        = string
  default     = "http://localhost:4566"
}

variable "queues" {
  description = "Filas de trabalho; cada uma ganha uma DLQ <nome>-dlq."
  type        = set(string)
  default     = ["raw-events", "processed-events", "datalake-events"]
}

variable "max_receive_count" {
  description = "Tentativas de recebimento antes de a mensagem ir para a DLQ."
  type        = number
  default     = 3
}

variable "datalake_bucket_name" {
  description = "Nome do bucket S3 do data lake (único globalmente na AWS real)."
  type        = string
  default     = "developer-metrics-datalake"
}
