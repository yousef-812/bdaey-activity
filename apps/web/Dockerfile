# One install for the whole workspace, with the sources in place: the shared store package is a
# workspace member, and the binaries npm links for each workspace only exist once its sources are
# there. The root lockfile describes all of them.
FROM node:26-alpine AS build
WORKDIR /repo
COPY . .
RUN rm -f package-lock.json && npm install --include=optional --no-audit --no-fund --fetch-retries=5 --fetch-timeout=60000
RUN npm run build --workspace @bdaey/web

FROM node:26-alpine AS runtime
WORKDIR /repo
ENV NODE_ENV=production
COPY --from=build /repo/apps/web/.next/standalone ./
COPY --from=build /repo/apps/web/.next/static ./apps/web/.next/static
COPY --from=build /repo/apps/web/public ./apps/web/public
EXPOSE 3000
USER node
CMD ["node", "apps/web/server.js"]