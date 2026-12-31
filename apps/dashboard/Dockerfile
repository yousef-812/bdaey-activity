# ---- build ----
FROM node:26-alpine AS build
WORKDIR /app
COPY packages/store-ui /packages/store-ui
COPY apps/dashboard/package.json apps/dashboard/package-lock.json ./
RUN npm install --no-audit --no-fund
COPY apps/dashboard/ ./
RUN npm run build

# ---- runtime ----
FROM nginx:alpine AS runtime
COPY --from=build /app/dist /usr/share/nginx/html
COPY apps/dashboard/nginx.conf /etc/nginx/conf.d/default.conf
EXPOSE 80