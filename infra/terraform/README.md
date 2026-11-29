# AWS infrastructure (Terraform)

Runs the three containers on ECS Fargate behind an Application Load Balancer, with PostgreSQL 17 on
RDS (pgvector), in `eu-west-1` (Ireland).

```
Internet ──HTTP──> ALB ── /api/*   ──> api   (Fargate, .NET)      ──┐
                       ── /agent/* ──> agent (Fargate, NestJS)     ──┼──> RDS PostgreSQL 17 (private subnets)
                       ── /*       ──> web   (Fargate, Next.js)      │
                                                                     └──> NVIDIA API (internet)
S3 (documents)   SQS (ingestion + dead-letter queue)   Secrets Manager (DB password, NVIDIA key, JWT key)
CloudWatch: logs per service, Container Insights, alarms -> SNS (5xx, p95 latency, unhealthy targets,
            DB CPU and storage, dead letters)
```

## Design choices

- **No NAT gateway** (about $35/month): tasks run in public subnets with public IPs so they can pull
  images and call NVIDIA; their security group only admits traffic from the ALB. The database is in
  private subnets with no internet route and only admits the tasks.
- **No secrets in Terraform state.** RDS generates and stores the database password
  (`manage_master_user_password`); Terraform only creates the NVIDIA and JWT secret containers, and you
  set their values with the AWS CLI. ECS injects all three as environment variables at start-up.
- **Least privilege.** The execution role can read exactly three secrets; the API task role can use one
  bucket and one queue.
- **Demo settings, not production:** HTTP only (add an ACM certificate and an HTTPS listener), single-AZ
  `db.t4g.micro`, no deletion protection, `force_destroy` on the bucket.

## Not wired up yet

S3 and SQS are provisioned and passed to the API (`Storage__DocumentsBucket`, `Ingestion__QueueUrl`), but
the application still stores uploaded files in Postgres and uses its Postgres-backed job queue (see
`docs/adr/0006-postgres-job-queue.md`). Switching ingestion to S3 + SQS is the planned follow-up.

## Not deployed

This configuration passes `terraform fmt -check` and `terraform validate` (also in CI). It has not been
applied: that needs an AWS account and costs money. Rough cost while running: Fargate (3 small tasks)
~$25/month, ALB ~$20, RDS db.t4g.micro ~$15, plus small amounts for logs, secrets and S3.

## Deploy, record, destroy

```bash
cd infra/terraform
terraform init
terraform plan -out plan.tfplan          # review: about 45 resources
terraform apply plan.tfplan

aws secretsmanager put-secret-value --secret-id "$(terraform output -raw nvidia_api_key_secret_arn)" --secret-string '<NVIDIA key>'
aws secretsmanager put-secret-value --secret-id "$(terraform output -raw jwt_key_secret_arn)" --secret-string "$(openssl rand -base64 48)"
aws ecs update-service --cluster mediclaim --service api --force-new-deployment   # pick up the secrets
aws ecs update-service --cluster mediclaim --service agent --force-new-deployment

open "$(terraform output -raw url)"       # record proof: screenshots, CloudWatch dashboard, alarms
terraform destroy                         # stop paying
```

The RDS master user is not a true superuser (`rds_superuser`), so it does not bypass row-level security;
`FORCE ROW LEVEL SECURITY` covers it as table owner, and the app still switches to `mediclaim_tenant`.
