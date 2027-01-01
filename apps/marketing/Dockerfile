# One install for the whole workspace, from the root, the way the other apps build: the
# lockfile at the root describes every workspace, and this app is one of them.
FROM node:26-alpine AS build
WORKDIR /repo
COPY . .
RUN rm -f package-lock.json && npm install --include=optional --no-audit --no-fund --fetch-retries=5 --fetch-timeout=60000
RUN npm run build --workspace @bdaey/marketing

FROM node:26-alpine AS runtime
WORKDIR /repo
ENV NODE_ENV=production
COPY --from=build /repo/apps/marketing/.next/standalone ./
COPY --from=build /repo/apps/marketing/.next/static ./apps/marketing/.next/static
COPY --from=build /repo/apps/marketing/public ./apps/marketing/public
EXPOSE 3000
USER node
CMD ["node", "apps/marketing/server.js"]
