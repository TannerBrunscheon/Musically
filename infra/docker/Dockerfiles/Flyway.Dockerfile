FROM flyway/flyway:13-alpine

COPY Musically.Database/migrations /flyway/sql/
