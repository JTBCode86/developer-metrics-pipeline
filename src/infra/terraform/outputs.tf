output "queue_urls" {
  description = "URLs das filas de trabalho."
  value       = { for name, queue in aws_sqs_queue.main : name => queue.url }
}

output "dlq_urls" {
  description = "URLs das DLQs."
  value       = { for name, queue in aws_sqs_queue.dlq : name => queue.url }
}

output "datalake_bucket" {
  description = "Bucket S3 do data lake."
  value       = aws_s3_bucket.datalake.bucket
}

output "dynamodb_tables" {
  description = "Tabelas DynamoDB."
  value       = [aws_dynamodb_table.events.name, aws_dynamodb_table.developer_summary.name]
}
