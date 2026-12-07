# syntax=docker/dockerfile:1
# SchoolOS web image (Next.js standalone output). Build from the repository root:
#   docker build -f src/web/Dockerfile -t schoolos-web .
#
# API_BASE_URL is a build-time argument because Next.js bakes the rewrite destination into
# the build. The browser never talks to the API directly; all /api/* calls stay same-origin
# and are proxied by this container (docs/security-plan.md §5 CORS).

FROM node:22-alpine AS deps
WORKDIR /app
COPY src/web/package.json src/web/package-lock.json ./
RUN npm ci

FROM node:22-alpine AS build
WORKDIR /app
ENV NEXT_TELEMETRY_DISABLED=1
COPY --from=deps /app/node_modules ./node_modules
COPY src/web/ ./
ARG API_BASE_URL=http://api:8080
ENV API_BASE_URL=$API_BASE_URL \
    NEXT_STANDALONE=1
RUN npm run build

FROM node:22-alpine AS runtime
WORKDIR /app
ENV NODE_ENV=production \
    NEXT_TELEMETRY_DISABLED=1 \
    PORT=3000 \
    HOSTNAME=0.0.0.0

RUN addgroup -g 1001 -S nodejs && adduser -S nextjs -u 1001

# `output: "standalone"` emits a minimal server plus only the traced dependencies.
COPY --from=build --chown=nextjs:nodejs /app/.next/standalone ./
COPY --from=build --chown=nextjs:nodejs /app/.next/static ./.next/static

USER nextjs
EXPOSE 3000

# 127.0.0.1, not localhost: Alpine resolves localhost to ::1 first and the standalone
# server binds IPv4 only, which made the probe fail against a healthy server.
HEALTHCHECK --interval=30s --timeout=5s --start-period=20s --retries=3 \
    CMD wget -qO- http://127.0.0.1:3000/en/login > /dev/null || exit 1

CMD ["node", "server.js"]
