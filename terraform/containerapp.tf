resource "azurerm_container_app" "streakly" {
  name                         = var.containerapp_name
  resource_group_name          = azurerm_resource_group.streakly.name
  container_app_environment_id = azurerm_container_app_environment.streakly.id
  revision_mode                = "Single"

  identity {
    type         = "UserAssigned"
    identity_ids = [azurerm_user_assigned_identity.streakly.id]
  }

  template {
    container {
      name   = "streakly"
      image  = var.image_name

      cpu    = 0.5
      memory = "1.0Gi"

      env {
        name  = "ASPNETCORE_ENVIRONMENT"
        value = "Production"
      }

      env {
        name        = "DATABASE_URL"
        secret_name = "database-url"
      }

      env {
        name  = "EmailSettings__SmtpHost"
        value = var.smtp_host
      }

      env {
        name  = "EmailSettings__SmtpPort"
        value = var.smtp_port
      }

      env {
        name        = "EmailSettings__SmtpUsername"
        secret_name = "smtp-username"
      }

      env {
        name        = "EmailSettings__SmtpPassword"
        secret_name = "smtp-password"
      }

      env {
        name  = "EmailSettings__FromEmail"
        value = var.smtp_from_email
      }

      env {
        name  = "EmailSettings__FromName"
        value = var.smtp_from_name
      }

      env {
        name  = "EmailSettings__UseSsl"
        value = var.smtp_use_ssl
      }

      env {
        name  = "AI__Provider"
        value = var.ai_provider
      }

      env {
        name        = "AI__OpenAI__ApiKey"
        secret_name = "ai-openai-api-key"
      }

      env {
        name  = "AI__OpenAI__Endpoint"
        value = var.ai_openai_endpoint
      }

      env {
        name  = "AI__OpenAI__ChatModel"
        value = var.ai_chat_model
      }

      env {
        name  = "AI__OpenAI__EmbeddingModel"
        value = var.ai_embedding_model
      }

      env {
        name  = "APPLICATIONINSIGHTS_CONNECTION_STRING"
        value = azurerm_application_insights.streakly.connection_string
      }

      liveness_probe {
        transport = "HTTP"
        port      = 8080
        path      = "/health/live"
      }

      readiness_probe {
        transport = "HTTP"
        port      = 8080
        path      = "/health/ready"
      }
    }

    min_replicas = 0
    max_replicas = 1
  }

  ingress {
    external_enabled = true
    target_port      = 8080

    traffic_weight {
      percentage      = 100
      latest_revision = true
    }
  }

  secret {
    name                = "database-url"
    key_vault_secret_id = azurerm_key_vault_secret.database_url.versionless_id
    identity            = azurerm_user_assigned_identity.streakly.id
  }

  secret {
    name                = "smtp-username"
    key_vault_secret_id = azurerm_key_vault_secret.smtp_username.versionless_id
    identity            = azurerm_user_assigned_identity.streakly.id
  }

  secret {
    name                = "smtp-password"
    key_vault_secret_id = azurerm_key_vault_secret.smtp_password.versionless_id
    identity            = azurerm_user_assigned_identity.streakly.id
  }

  secret {
    name                = "ai-openai-api-key"
    key_vault_secret_id = azurerm_key_vault_secret.ai_openai_api_key.versionless_id
    identity            = azurerm_user_assigned_identity.streakly.id
  }

  depends_on = [azurerm_role_assignment.app_kv_secrets_user]
}
