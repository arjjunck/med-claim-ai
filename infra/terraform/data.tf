# PostgreSQL 17 on RDS supports the pgvector extension (CREATE EXTENSION vector), used for halfvec + HNSW.
resource "aws_db_subnet_group" "main" {
  name       = "${var.project}-db"
  subnet_ids = aws_subnet.private[*].id
}

resource "aws_db_instance" "main" {
  identifier     = "${var.project}-db"
  engine         = "postgres"
  engine_version = "17"
  instance_class = var.db_instance_class

  db_name  = "mediclaim_ai"
  username = "mediclaim"
  # RDS generates the password and keeps it in Secrets Manager; it never appears in Terraform state.
  manage_master_user_password = true

  allocated_storage     = 20
  max_allocated_storage = 50
  storage_type          = "gp3"
  storage_encrypted     = true

  db_subnet_group_name   = aws_db_subnet_group.main.name
  vpc_security_group_ids = [aws_security_group.db.id]
  publicly_accessible    = false
  multi_az               = false

  backup_retention_period      = 7
  auto_minor_version_upgrade   = true
  deletion_protection          = false # demo environment: allows terraform destroy
  skip_final_snapshot          = true
  performance_insights_enabled = true
}

# Uploaded PDFs (the app currently stores files in Postgres; see docs/adr).
resource "aws_s3_bucket" "documents" {
  bucket_prefix = "${var.project}-documents-"
  force_destroy = true # demo environment
}

resource "aws_s3_bucket_public_access_block" "documents" {
  bucket                  = aws_s3_bucket.documents.id
  block_public_acls       = true
  block_public_policy     = true
  ignore_public_acls      = true
  restrict_public_buckets = true
}

resource "aws_s3_bucket_server_side_encryption_configuration" "documents" {
  bucket = aws_s3_bucket.documents.id
  rule {
    apply_server_side_encryption_by_default {
      sse_algorithm = "aws:kms"
    }
  }
}

resource "aws_s3_bucket_versioning" "documents" {
  bucket = aws_s3_bucket.documents.id
  versioning_configuration {
    status = "Enabled"
  }
}

resource "aws_s3_bucket_lifecycle_configuration" "documents" {
  bucket = aws_s3_bucket.documents.id
  rule {
    id     = "expire-old-versions"
    status = "Enabled"
    filter {}
    noncurrent_version_expiration {
      noncurrent_days = 30
    }
  }
}

# Ingestion queue with a dead-letter queue (messages that fail 5 times).
resource "aws_sqs_queue" "ingestion_dlq" {
  name                      = "${var.project}-ingestion-dlq"
  message_retention_seconds = 1209600
  sqs_managed_sse_enabled   = true
}

resource "aws_sqs_queue" "ingestion" {
  name                       = "${var.project}-ingestion"
  visibility_timeout_seconds = 300
  sqs_managed_sse_enabled    = true
  redrive_policy = jsonencode({
    deadLetterTargetArn = aws_sqs_queue.ingestion_dlq.arn
    maxReceiveCount     = 5
  })
}

# Application secrets. Terraform creates the containers; values are set out of band so they never
# enter Terraform state:
#   aws secretsmanager put-secret-value --secret-id <nvidia_api_key_secret_arn> --secret-string '<key>'
resource "aws_secretsmanager_secret" "nvidia_api_key" {
  name_prefix = "${var.project}/nvidia-api-key-"
}

resource "aws_secretsmanager_secret" "jwt_key" {
  name_prefix = "${var.project}/jwt-key-"
}
