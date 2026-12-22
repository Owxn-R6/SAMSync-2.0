# ORBIT's front door. The pages live with the service now (orbit/), so this only passes requests on to ca-orbit-api (API_UPSTREAM_URL)
FROM public.ecr.aws/nginx/nginx-unprivileged:1.27-alpine
ENV API_UPSTREAM_URL=http://localhost:8080
COPY nginx.conf.template /etc/nginx/templates/default.conf.template
EXPOSE 8080
