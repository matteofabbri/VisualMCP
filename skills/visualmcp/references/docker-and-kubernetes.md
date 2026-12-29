# Docker and Kubernetes

[Skill](../SKILL.md) › Docker and Kubernetes

They use the `docker`, `kubectl` and `helm` already on the machine. When one is missing the tool
says so: report it, do not install it.

## Docker

| Task | Call |
|---|---|
| is the engine up, what is running | `docker_status`, `docker_ps` |
| why did a container fail | `docker_logs`, `docker_inspect` |
| a compose file | `docker_compose{action, file}` |
| start, stop, restart one container | `docker_control` |
| a database only for a test run | a `container` step in `run_plan`: it waits until ready and always removes it. Not `docker_run` |

`docker_prune`, `docker_rm` with volumes and `docker_image_rm` delete data: ask first.

## Kubernetes

| Task | Call |
|---|---|
| which cluster am I on | `k8s_context` — always before a change |
| what is there, what is wrong | `k8s_get`, `k8s_describe`, `k8s_logs{previous: true}` after a crash |
| check a manifest or a chart without a cluster | `k8s_validate`, `k8s_kustomize`, `k8s_helm` (`template`, `lint`) |
| reach a service locally | `k8s_port_forward` — `stop` it when done |
| apply, delete, restart, run a command in a pod | `k8s_apply`, `k8s_delete`, `k8s_rollout`, `k8s_exec` |

The last row needs `confirm: true`. `k8s_apply` is a dry run until `dryRun: false`: show the user
the context and the dry-run result, and pass `confirm` only after they agree.
