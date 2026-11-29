variable "project" {
  description = "Name prefix for every resource."
  type        = string
  default     = "mediclaim"
}

variable "region" {
  description = "AWS region. eu-west-1 (Ireland) keeps EU medical data in the EU."
  type        = string
  default     = "eu-west-1"
}

variable "api_image" {
  description = "Container image for the .NET API."
  type        = string
  default     = "arjjunck/mediclaim-api:latest"
}

variable "agent_image" {
  description = "Container image for the NestJS compliance agent."
  type        = string
  default     = "arjjunck/mediclaim-agent:latest"
}

variable "web_image" {
  description = "Container image for the Next.js web app."
  type        = string
  default     = "arjjunck/mediclaim-web:latest"
}

variable "db_instance_class" {
  description = "RDS instance class. db.t4g.micro is the cheapest that runs PostgreSQL 17 with pgvector."
  type        = string
  default     = "db.t4g.micro"
}

variable "alarm_email" {
  description = "Optional email address for CloudWatch alarm notifications (confirm the subscription email)."
  type        = string
  default     = ""
}

variable "desired_count" {
  description = "Tasks per service."
  type        = number
  default     = 1
}
