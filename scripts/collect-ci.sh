#!/usr/bin/env bash
# Свидетельства по составу и уязвимостям собранного образа. Запускается в CI,
# образ support-desk-api:ci к этому моменту уже собран.
# Инструменты те же, что в S11, и закреплены по тегу и digest.
set -euo pipefail

SYFT='anchore/syft:v1.57.1@sha256:03215d0e98b661d0ecbc8575dbc14d65be1743b5de5df6410aecb7e80f95b060'
TRIVY='aquasec/trivy:0.76.2@sha256:8f6bb947dbc528902e11f2f5be52f7b519f6a39d5d148f41166f2040499768fb'
IMAGE='support-desk-api:ci'
OUT='security-evidence'

mkdir -p "$OUT" .trivy-cache
workdir="$(pwd)"

# Ведомость компонентов собранного образа в формате CycloneDX.
docker run --rm -v /var/run/docker.sock:/var/run/docker.sock -v "$workdir:/workspace" -w /workspace \
  "$SYFT" "$IMAGE" -o "cyclonedx-json@1.7=/workspace/$OUT/image.cdx.json"

# Анализ зависимостей по lock-файлу проекта веб-API.
docker run --rm -v "$workdir:/workspace" -v "$workdir/.trivy-cache:/trivy-cache" -w /workspace \
  "$TRIVY" --cache-dir /trivy-cache fs --scanners vuln --format json \
  --output "$OUT/sca.json" src/SupportDesk.Api

# Уязвимости собранного образа, те системных пакетов и среды выполнения.
docker run --rm -v /var/run/docker.sock:/var/run/docker.sock -v "$workdir:/workspace" \
  -v "$workdir/.trivy-cache:/trivy-cache" -w /workspace \
  "$TRIVY" --cache-dir /trivy-cache image --scanners vuln --format json \
  --output "$OUT/image-scan.json" "$IMAGE"

# Уязвимости по самой ведомости компонентов.
docker run --rm -v "$workdir:/workspace" -v "$workdir/.trivy-cache:/trivy-cache" -w /workspace \
  "$TRIVY" --cache-dir /trivy-cache sbom --scanners vuln --format json \
  --output "$OUT/sbom-sca.json" "$OUT/image.cdx.json"

# Версия Trivy и дата базы уязвимостей, на которой получены отчеты.
docker run --rm -v "$workdir/.trivy-cache:/trivy-cache" "$TRIVY" --cache-dir /trivy-cache --version \
  > "$OUT/trivy-version.txt" || echo "версию базы получить не удалось" > "$OUT/trivy-version.txt"

sha256sum "$OUT"/*.json > "$OUT/report-sha256.txt"
