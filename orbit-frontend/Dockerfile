# ORBIT's web UI is plain HTML/CSS/JS (ported as-is from the PowerShell build's web\ folder), so there is no build step:
# nginx serves public/ and proxies /api/ to ca-orbit-api (API_UPSTREAM_URL).
FROM nginx:1.27-alpine AS runtime
ENV API_UPSTREAM_URL=http://localhost:8080

COPY nginx.conf.template /etc/nginx/templates/default.conf.template
COPY public/ /usr/share/nginx/html/

EXPOSE 80
