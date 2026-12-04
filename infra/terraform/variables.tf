variable "region" {
  type    = string
  default = "us-east-1"
}

variable "environment" {
  type    = string
  default = "simulation"
}

variable "name" {
  type    = string
  default = "digitalbank"
}

variable "vpc_cidr" {
  type    = string
  default = "10.40.0.0/16"
}

variable "certificate_arn" {
  description = "ACM certificate for the HTTPS listener."
  type        = string
}

variable "public_base_url" {
  description = "Public URL of the site (used in password-reset links), e.g. https://bank-sim.example.com"
  type        = string
}

variable "image_tag" {
  description = "Initial image tag; the deploy workflow registers new task definitions per release."
  type        = string
  default     = "latest"
}

variable "api_desired_count" {
  type    = number
  default = 2
}

variable "db_instance_class" {
  type    = string
  default = "db.t4g.micro"
}

variable "db_multi_az" {
  type    = bool
  default = true
}

variable "github_repository" {
  description = "owner/repo allowed to deploy via GitHub OIDC."
  type        = string
}
