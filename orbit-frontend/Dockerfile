# ORBIT's front door. The pages live with the service now (orbit/), so this only passes requests on to ca-orbit-api (API_UPSTREAM_URL)
FROM public.ecr.aws/nginx/nginx-unprivileged:1.30-alpine@sha256:b21a4fb0c5ab736b3f6f6f268d1b99880a1e5b3d45bab58791280ec317aaa25d
ENV API_UPSTREAM_URL=http://localhost:8080
COPY nginx.conf.template /etc/nginx/templates/default.conf.template
# The pinned base can lag Alpine's security fixes (busybox CVE-2026-124747); image-scan.yml fails on fixable HIGH/CRITICAL
USER root
RUN apk upgrade --no-cache
# nginx-unprivileged already runs as uid 101; stated so scanners can see it
USER 101
EXPOSE 8080
