locals {
  db_password_secret = aws_db_instance.main.master_user_secret[0].secret_arn
  services = {
    api   = { port = 8080, health = "/api/health", cpu = 512, memory = 1024, image = var.api_image }
    agent = { port = 3001, health = "/agent/health", cpu = 256, memory = 512, image = var.agent_image }
    web   = { port = 3000, health = "/", cpu = 256, memory = 512, image = var.web_image }
  }
}

# ---------- Load balancer: /api/* -> API, /agent/* -> agent, everything else -> web ----------
resource "aws_lb" "main" {
  name               = "${var.project}-alb"
  load_balancer_type = "application"
  security_groups    = [aws_security_group.alb.id]
  subnets            = aws_subnet.public[*].id
  idle_timeout       = 180 # streamed answers and agent reviews can take a while
}

resource "aws_lb_target_group" "service" {
  for_each    = local.services
  name        = "${var.project}-${each.key}"
  port        = each.value.port
  protocol    = "HTTP"
  target_type = "ip"
  vpc_id      = aws_vpc.main.id

  health_check {
    path                = each.value.health
    matcher             = "200"
    interval            = 30
    healthy_threshold   = 2
    unhealthy_threshold = 3
  }
}

resource "aws_lb_listener" "http" {
  load_balancer_arn = aws_lb.main.arn
  port              = 80
  protocol          = "HTTP"

  default_action {
    type             = "forward"
    target_group_arn = aws_lb_target_group.service["web"].arn
  }
}

resource "aws_lb_listener_rule" "api" {
  listener_arn = aws_lb_listener.http.arn
  priority     = 10
  action {
    type             = "forward"
    target_group_arn = aws_lb_target_group.service["api"].arn
  }
  condition {
    path_pattern {
      values = ["/api/*"]
    }
  }
}

resource "aws_lb_listener_rule" "agent" {
  listener_arn = aws_lb_listener.http.arn
  priority     = 20
  action {
    type             = "forward"
    target_group_arn = aws_lb_target_group.service["agent"].arn
  }
  condition {
    path_pattern {
      values = ["/agent/*"]
    }
  }
}

# ---------- IAM ----------
data "aws_iam_policy_document" "ecs_assume" {
  statement {
    actions = ["sts:AssumeRole"]
    principals {
      type        = "Service"
      identifiers = ["ecs-tasks.amazonaws.com"]
    }
  }
}

# Execution role: what ECS needs to start tasks (pull images, write logs, read the three secrets).
resource "aws_iam_role" "execution" {
  name               = "${var.project}-ecs-execution"
  assume_role_policy = data.aws_iam_policy_document.ecs_assume.json
}

resource "aws_iam_role_policy_attachment" "execution" {
  role       = aws_iam_role.execution.name
  policy_arn = "arn:aws:iam::aws:policy/service-role/AmazonECSTaskExecutionRolePolicy"
}

data "aws_iam_policy_document" "read_secrets" {
  statement {
    actions   = ["secretsmanager:GetSecretValue"]
    resources = [local.db_password_secret, aws_secretsmanager_secret.nvidia_api_key.arn, aws_secretsmanager_secret.jwt_key.arn]
  }
}

resource "aws_iam_role_policy" "execution_secrets" {
  name   = "read-app-secrets"
  role   = aws_iam_role.execution.id
  policy = data.aws_iam_policy_document.read_secrets.json
}

# Task role: what the API itself may call. Least privilege: this bucket and this queue only.
resource "aws_iam_role" "api_task" {
  name               = "${var.project}-api-task"
  assume_role_policy = data.aws_iam_policy_document.ecs_assume.json
}

data "aws_iam_policy_document" "api_task" {
  statement {
    actions   = ["s3:GetObject", "s3:PutObject", "s3:DeleteObject"]
    resources = ["${aws_s3_bucket.documents.arn}/*"]
  }
  statement {
    actions   = ["sqs:SendMessage", "sqs:ReceiveMessage", "sqs:DeleteMessage", "sqs:ChangeMessageVisibility", "sqs:GetQueueAttributes"]
    resources = [aws_sqs_queue.ingestion.arn]
  }
}

resource "aws_iam_role_policy" "api_task" {
  name   = "documents-and-ingestion"
  role   = aws_iam_role.api_task.id
  policy = data.aws_iam_policy_document.api_task.json
}

# ---------- ECS ----------
resource "aws_ecs_cluster" "main" {
  name = var.project
  setting {
    name  = "containerInsights"
    value = "enabled"
  }
}

resource "aws_cloudwatch_log_group" "service" {
  for_each          = local.services
  name              = "/ecs/${var.project}/${each.key}"
  retention_in_days = 14
}

locals {
  base_url = "http://${aws_lb.main.dns_name}"

  environment = {
    api = {
      ASPNETCORE_ENVIRONMENT     = "Production"
      Database__Host             = aws_db_instance.main.address
      Database__Username         = aws_db_instance.main.username
      Database__Name             = aws_db_instance.main.db_name
      Database__SslMode          = "Require"
      Database__MigrateOnStartup = "true"
      Jwt__Issuer                = "MediClaimAI"
      Jwt__Audience              = "MediClaimAIUsers"
      Cors__AllowedOrigins__0    = local.base_url
      Storage__DocumentsBucket   = aws_s3_bucket.documents.bucket
      Ingestion__QueueUrl        = aws_sqs_queue.ingestion.url
    }
    agent = {
      PGHOST            = aws_db_instance.main.address
      PGDATABASE        = aws_db_instance.main.db_name
      PGUSER            = aws_db_instance.main.username
      PGSSLMODE         = "require"
      JWT_ISSUER        = "MediClaimAI"
      JWT_AUDIENCE      = "MediClaimAIUsers"
      MEDICLAIM_API_URL = local.base_url
    }
    web = {
      API_UPSTREAM   = local.base_url
      AGENT_UPSTREAM = local.base_url
    }
  }

  secrets = {
    api = {
      Database__Password = "${local.db_password_secret}:password::"
      OpenAI__ApiKey     = aws_secretsmanager_secret.nvidia_api_key.arn
      Jwt__Key           = aws_secretsmanager_secret.jwt_key.arn
    }
    agent = {
      PGPASSWORD     = "${local.db_password_secret}:password::"
      NVIDIA_API_KEY = aws_secretsmanager_secret.nvidia_api_key.arn
      JWT_KEY        = aws_secretsmanager_secret.jwt_key.arn
    }
    web = {}
  }
}

resource "aws_ecs_task_definition" "service" {
  for_each                 = local.services
  family                   = "${var.project}-${each.key}"
  requires_compatibilities = ["FARGATE"]
  network_mode             = "awsvpc"
  cpu                      = each.value.cpu
  memory                   = each.value.memory
  execution_role_arn       = aws_iam_role.execution.arn
  task_role_arn            = each.key == "api" ? aws_iam_role.api_task.arn : null

  runtime_platform {
    operating_system_family = "LINUX"
    cpu_architecture        = "X86_64"
  }

  container_definitions = jsonencode([{
    name         = each.key
    image        = each.value.image
    essential    = true
    portMappings = [{ containerPort = each.value.port, protocol = "tcp" }]
    environment  = [for k, v in local.environment[each.key] : { name = k, value = v }]
    secrets      = [for k, v in local.secrets[each.key] : { name = k, valueFrom = v }]
    logConfiguration = {
      logDriver = "awslogs"
      options = {
        awslogs-group         = aws_cloudwatch_log_group.service[each.key].name
        awslogs-region        = var.region
        awslogs-stream-prefix = each.key
      }
    }
  }])
}

resource "aws_ecs_service" "service" {
  for_each        = local.services
  name            = each.key
  cluster         = aws_ecs_cluster.main.id
  task_definition = aws_ecs_task_definition.service[each.key].arn
  desired_count   = var.desired_count
  launch_type     = "FARGATE"

  network_configuration {
    subnets          = aws_subnet.public[*].id
    security_groups  = [aws_security_group.tasks.id]
    assign_public_ip = true
  }

  load_balancer {
    target_group_arn = aws_lb_target_group.service[each.key].arn
    container_name   = each.key
    container_port   = each.value.port
  }

  deployment_circuit_breaker {
    enable   = true
    rollback = true
  }

  depends_on = [aws_lb_listener.http]
}
