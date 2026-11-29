output "url" {
  description = "Public URL of the app (HTTP; add an ACM certificate and an HTTPS listener for real use)."
  value       = "http://${aws_lb.main.dns_name}"
}

output "database_endpoint" {
  value = aws_db_instance.main.address
}

output "database_password_secret_arn" {
  description = "RDS-managed master password (Secrets Manager)."
  value       = aws_db_instance.main.master_user_secret[0].secret_arn
}

output "nvidia_api_key_secret_arn" {
  description = "Set its value before the services can start: aws secretsmanager put-secret-value ..."
  value       = aws_secretsmanager_secret.nvidia_api_key.arn
}

output "jwt_key_secret_arn" {
  value = aws_secretsmanager_secret.jwt_key.arn
}

output "documents_bucket" {
  value = aws_s3_bucket.documents.bucket
}

output "ingestion_queue_url" {
  value = aws_sqs_queue.ingestion.url
}
