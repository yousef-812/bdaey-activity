FROM node:26-alpine AS build
WORKDIR /repo
COPY . .
RUN rm -f package-lock.json && npm install --include=optional --no-audit --no-fund --fetch-retries=5 --fetch-timeout=60000
RUN npm run build --workspace @bdaey/dashboard

FROM nginx:alpine AS runtime
COPY --from=build /repo/apps/dashboard/dist /usr/share/nginx/html
COPY apps/dashboard/nginx.conf /etc/nginx/conf.d/default.conf
EXPOSE 80