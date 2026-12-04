output "alb_dns_name" { value = aws_lb.main.dns_name }
output "ecr_repository" { value = aws_ecr_repository.api.name }
output "ecs_cluster" { value = aws_ecs_cluster.main.name }
output "ecs_service" { value = aws_ecs_service.api.name }
output "ecs_migration_task_family" { value = aws_ecs_task_definition.migrate.family }
output "ecs_subnets" { value = join(",", aws_subnet.private[*].id) }
output "ecs_security_group" { value = aws_security_group.api.id }
output "deploy_role_arn" { value = aws_iam_role.deploy.arn }
