variable "location" {
  type    = string
  default = "polandcentral"
}

variable "resource_group_name" {
  type    = string
  default = "rg-streakly"
}

variable "containerapp_name" {
  type    = string
  default = "streakly-app"
}

variable "environment_name" {
  type    = string
  default = "env-streakly"
}

variable "image_name" {
  type    = string
  default = "bykeny/habit-goal-tracker:latest"
}

variable "postgres_server_name" {
  type    = string
  default = "psql-streakly-prod"
}

variable "postgres_admin_username" {
  type    = string
  default = "streaklyadmin"
}

variable "postgres_admin_password" {
  type      = string
  sensitive = true
}

variable "storage_account_name" {
  type    = string
  default = "ststreaklyavatars"
}

variable "key_vault_name" {
  type    = string
  default = "kv-streakly-prod"
}

variable "smtp_host" {
  type    = string
  default = "smtp.gmail.com"
}

variable "smtp_port" {
  type    = string
  default = "587"
}

variable "smtp_username" {
  type = string
}

variable "smtp_password" {
  type      = string
  sensitive = true
}

variable "smtp_from_email" {
  type    = string
  default = "streaklyapp@gmail.com"
}

variable "smtp_from_name" {
  type    = string
  default = "Streakly"
}

variable "smtp_use_ssl" {
  type    = string
  default = "true"
}

variable "ai_provider" {
  type    = string
  default = "None"
}

variable "ai_openai_api_key" {
  type      = string
  sensitive = true
  default   = ""
}

variable "ai_openai_endpoint" {
  type    = string
  default = ""
}

variable "ai_chat_model" {
  type    = string
  default = "gpt-4o-mini"
}

variable "ai_embedding_model" {
  type    = string
  default = "text-embedding-3-small"
}

variable "appinsights_name" {
  type    = string
  default = "appi-streakly"
}
