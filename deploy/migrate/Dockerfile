# DEPLOY-API: the one-shot migrate image. Build context = deploy/migrate, after build-scripts.sh has generated sql/.
#   deploy/migrate/build-scripts.sh && docker build -t ams-migrate deploy/migrate
# A psql client only (postgres:17-alpine); no EF, no .NET. Runs as the image's non-root postgres user.
FROM postgres:17-alpine
COPY run.sh 00-bootstrap.sql 99-grants.sql expect.env /migrate/
COPY sql/ /migrate/sql/
# DEPLOY-FIX-1: the post-deploy checks (deploy/checks.sh reads expect.env and checks/*.sql from this image).
COPY checks/ /migrate/checks/
RUN chmod 0755 /migrate /migrate/sql /migrate/checks /migrate/run.sh \
    && chmod 0644 /migrate/*.sql /migrate/sql/*.sql /migrate/expect.env /migrate/checks/*.sql \
    && [ "$(ls /migrate/sql/[0-9][0-9]-*.sql | wc -l)" -eq 7 ] \
    && for f in fin_balance_check fin_sponsorship_check fin_loan_check fin_party_check; do [ -s "/migrate/checks/$f.sql" ]; done \
    && grep -qxE 'EXPECT_CATALOG=[0-9]+' /migrate/expect.env
USER postgres
WORKDIR /migrate
ENTRYPOINT ["/migrate/run.sh"]
