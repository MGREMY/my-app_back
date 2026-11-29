# Continuous integration

> **Read this when** you change a GitHub workflow, the Docker image build, or the coverage reporting.

## Workflows

| File | Trigger | What it does |
|------|---------|--------------|
| `pull_request.yml` | Every pull request and push to `main` | Job `test`: restore, build, `dotnet test --no-build --coverlet --report-trx` (Testcontainers uses the Docker engine of the runner), then uploads the `test-results` (TRX) and `coverage` (Cobertura, OpenCover) artifacts, also when tests fail. Job `codecov`: opt-in, calls `reusable_codecov.yml` after `test`. |
| `reusable_codecov.yml` | `workflow_call` | Downloads the `coverage` artifact and uploads the Cobertura files with `codecov/codecov-action`, authenticated with OIDC. |
| `create_docker_image.yml` | A published release | Builds the two images for `linux/amd64` and `linux/arm64` and pushes them to `ghcr.io` (see below). |

## Docker images

| Image | Dockerfile | Name |
|-------|------------|------|
| API | `docker/myApp/Dockerfile` | `ghcr.io/<owner>/<repo>` |
| Gateway | `docker/gateway/Dockerfile` | `ghcr.io/<owner>/<repo>-gateway` |

The `build` job is a matrix of image × platform: each pushes its image by digest and uploads the digest as an
artifact named `digests-<image>-<platform>`. The `merge` job is a matrix of images: it downloads the digests of its
own image only (`digests-<image>-*`) and creates the multi-architecture manifest, tagged with the release tag and
`latest`. Image names are lowercased (`IMAGE_NAME_LC`): the registry refuses uppercase.

Both Dockerfiles restore and publish their own project only, in `Release`, and run as the `app` user. Their
`entrypoint.sh` sets `ASPNETCORE_HTTP_PORTS=8080` explicitly, even though it is the default of the `aspnet` image:
the port must not change with a base image update.

To add an image, add a Dockerfile under `docker/<name>/` and an entry in both matrices.

## Conventions

- GitHub forbids sub-folders in `.github/workflows`: reusable workflows are prefixed `reusable_` and named
  `"Reusable - <Name>"`. File names are snake_case.
- Permissions: `contents: read` at workflow level. A job needing more declares it itself (`id-token: write` on the
  `codecov` job only).

## What the CI produces

The job status (exit code of the test platform) is the only built-in signal, and the artifacts are on the run summary
page. The template posts nothing on pull requests: integrations are provided, never imposed.

## Codecov

Codecov is the only reporting integration, disabled by default. To enable it:

1. link the repository on codecov.io (Codecov GitHub app);
2. set the repository variable `CODECOV_ENABLED` to `true` (Settings > Secrets and variables > Actions > Variables).

No token is stored: the upload uses OIDC. Codecov then posts its own comment and checks.

Test results are not sent to Codecov: Test Analytics only accepts JUnit XML, not TRX. Once
`Microsoft.Testing.Extensions.JUnitReport` is stable, add `--report-junit` and a second upload with
`report_type: test_results` (see the comment in `reusable_codecov.yml`).
