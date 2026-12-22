FROM public.ecr.aws/docker/library/node:22-alpine AS build
WORKDIR /app

COPY package*.json ./
RUN npm ci

COPY . ./
RUN npm run build

FROM public.ecr.aws/nginx/nginx-unprivileged:1.27-alpine AS runtime
ENV API_UPSTREAM_URL=http://localhost:5000

COPY nginx.conf.template /etc/nginx/templates/default.conf.template
COPY security-headers.conf /etc/nginx/snippets/security-headers.conf
COPY --from=build /app/dist /usr/share/nginx/html

# nginx-unprivileged already runs as uid 101; stated so scanners can see it
USER 101
EXPOSE 8080
