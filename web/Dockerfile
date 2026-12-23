FROM node:24-alpine AS build
WORKDIR /src
COPY package.json package-lock.json ./
COPY apps/clinic/package.json apps/clinic/
COPY apps/react-demo/package.json apps/react-demo/
COPY packages/api-client/package.json packages/api-client/
COPY packages/form-engine/package.json packages/form-engine/
COPY packages/form-view/package.json packages/form-view/
COPY e2e/package.json e2e/
RUN npm ci --no-audit --no-fund
COPY apps/ apps/
COPY packages/ packages/
RUN npm run build

# Runs as a user that is not root.
FROM nginxinc/nginx-unprivileged:stable-alpine-slim
# Each request needs two connections, and the default of 1024 for a worker process is not enough under load.
USER root
# The base image is often older than the repairs of its packages. The published image takes them, and a local one does not
# need the package server.
ARG UPGRADE_PACKAGES=false
RUN [ "$UPGRADE_PACKAGES" = false ] || apk upgrade --no-cache
RUN sed -i 's/worker_connections .*/worker_connections  8192;/' /etc/nginx/nginx.conf && grep -q 8192 /etc/nginx/nginx.conf
USER 101
COPY nginx.conf /etc/nginx/conf.d/default.conf
COPY --from=build /src/apps/clinic/dist/clinic/browser /usr/share/nginx/html
COPY --from=build /src/apps/react-demo/dist /usr/share/nginx/html/react
