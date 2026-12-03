FROM node:22-alpine
WORKDIR /app
COPY package.json ./
COPY src ./src
ENV NODE_ENV=production PORT=47900 TTS_RELAY_DATA=/data/relay.ndjson
VOLUME /data
USER node
EXPOSE 47900
HEALTHCHECK CMD wget -qO- --header="Authorization: Bearer $TTS_RELAY_TOKEN" http://127.0.0.1:47900/v1/status >/dev/null || exit 1
CMD ["node", "src/main.js"]
