FROM public.ecr.aws/docker/library/node:26-alpine@sha256:5f34ae846dc28d3666d2929d94301a3cf79ca946c36f467525ee869dfb171e33 AS build
WORKDIR /app

COPY package*.json ./
RUN npm ci

COPY . ./
RUN npm run build

FROM public.ecr.aws/nginx/nginx-unprivileged:1.31-alpine@sha256:91ef99031c8597c197829080207d8c44cf057ec0f9bbd3b1bfe5824281b4900c AS runtime
ENV API_UPSTREAM_URL=http://localhost:5000

COPY nginx.conf.template /etc/nginx/templates/default.conf.template
COPY security-headers.conf /etc/nginx/snippets/security-headers.conf
COPY --from=build /app/dist /usr/share/nginx/html

# The pinned base can lag Alpine's security fixes (busybox CVE-2026-124747); image-scan.yml fails on fixable HIGH/CRITICAL
USER root
RUN apk upgrade --no-cache
# nginx-unprivileged already runs as uid 101; stated so scanners can see it
USER 101
EXPOSE 8080
