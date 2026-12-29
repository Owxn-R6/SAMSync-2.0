# ORBIT's front door. The pages live with the service now (orbit/), so this only passes requests on to ca-orbit-api (API_UPSTREAM_URL)
FROM public.ecr.aws/nginx/nginx-unprivileged:1.31-alpine@sha256:91ef99031c8597c197829080207d8c44cf057ec0f9bbd3b1bfe5824281b4900c
ENV API_UPSTREAM_URL=http://localhost:8080
COPY nginx.conf.template /etc/nginx/templates/default.conf.template
# The pinned base can lag Alpine's security fixes (busybox CVE-2026-124747); image-scan.yml fails on fixable HIGH/CRITICAL
USER root
RUN apk upgrade --no-cache
# nginx-unprivileged already runs as uid 101; stated so scanners can see it
USER 101
EXPOSE 8080
