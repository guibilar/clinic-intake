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

# The official image, because it gets the repairs of nginx weeks before the one that is ready for a user without root.
FROM nginx:stable-alpine-slim
# The published image also takes the repairs of the other packages. A local one does not need the package server.
ARG UPGRADE_PACKAGES=false
RUN [ "$UPGRADE_PACKAGES" = false ] || apk upgrade --no-cache
# Without root, nginx can write only to /tmp. Each request needs two connections, and the default of 1024 for a worker
# process is not enough under load.
RUN sed -i -e '/^user /d' -e 's|^pid .*|pid /tmp/nginx.pid;|' -e 's/worker_connections .*/worker_connections 8192;/' \
    -e 's|^http {|&\n    client_body_temp_path /tmp/client_temp;\n    proxy_temp_path /tmp/proxy_temp;\n    fastcgi_temp_path /tmp/fastcgi_temp;\n    uwsgi_temp_path /tmp/uwsgi_temp;\n    scgi_temp_path /tmp/scgi_temp;|' \
    /etc/nginx/nginx.conf && grep -q 8192 /etc/nginx/nginx.conf && grep -q /tmp/nginx.pid /etc/nginx/nginx.conf
USER 101
EXPOSE 8080
COPY nginx.conf /etc/nginx/conf.d/default.conf
COPY --from=build /src/apps/clinic/dist/clinic/browser /usr/share/nginx/html
COPY --from=build /src/apps/react-demo/dist /usr/share/nginx/html/react
