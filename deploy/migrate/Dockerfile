# DEPLOY-API: the one-shot migrate image. Build context = deploy/migrate, after build-scripts.sh has generated sql/.
#   deploy/migrate/build-scripts.sh && docker build -t ams-migrate deploy/migrate
# A psql client only (postgres:17-alpine); no EF, no .NET. Runs as the image's non-root postgres user.
FROM postgres:17-alpine
COPY run.sh 00-bootstrap.sql 99-grants.sql /migrate/
COPY sql/ /migrate/sql/
RUN chmod 0755 /migrate /migrate/sql /migrate/run.sh \
    && chmod 0644 /migrate/*.sql /migrate/sql/*.sql \
    && [ "$(ls /migrate/sql/[0-9][0-9]-*.sql | wc -l)" -eq 7 ]
USER postgres
WORKDIR /migrate
ENTRYPOINT ["/migrate/run.sh"]
