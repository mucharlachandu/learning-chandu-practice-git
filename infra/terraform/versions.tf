terraform {
  required_version = ">= 1.9"
  required_providers {
    aws    = { source = "hashicorp/aws", version = "~> 6.0" }
    random = { source = "hashicorp/random", version = "~> 3.6" }
  }
  # Configure remote state before real use, e.g.:
  # backend "s3" { bucket = "<state-bucket>" key = "digitalbank/terraform.tfstate" region = "<region>" use_lockfile = true }
}

provider "aws" {
  region = var.region
  default_tags {
    tags = { Project = "digitalbank-simulation", Environment = var.environment, ManagedBy = "terraform", DataClass = "synthetic" }
  }
}
