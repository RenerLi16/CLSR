# Hosted CLSR support service. Build from the project root:
#   docker build -f backend/stage5/deploy/Dockerfile -t clsr-support .
# Only the files named here enter the image (see Dockerfile.dockerignore). No game assets, tests or settings.
FROM python:3.13-slim

ENV PYTHONDONTWRITEBYTECODE=1 PYTHONUNBUFFERED=1
WORKDIR /app
COPY backend/stage5/deploy/requirements.txt /tmp/requirements.txt
RUN pip install --no-cache-dir --require-hashes -r /tmp/requirements.txt && rm /tmp/requirements.txt

COPY backend/openai_provider.py backend/support.py backend/
COPY backend/stage5/__init__.py backend/stage5/choices.py backend/stage5/contract.py backend/stage5/display.py backend/stage5/facts.py \
     backend/stage5/insights.py backend/stage5/planner.py \
     backend/stage5/prompt.py backend/stage5/providers.py backend/stage5/quota.py backend/stage5/rooms.py \
     backend/stage5/server.py backend/stage5/sessions.py backend/stage5/versions.py backend/stage5/web.py backend/stage5/
COPY backend/stage5/resources/catalog_v2.json backend/stage5/resources/hosted_board_v3.json \
     backend/stage5/resources/display_zh_Hans.json \
     backend/stage5/resources/rules_v2.md backend/stage5/resources/input_guide_v2.md \
     backend/stage5/resources/role_direct_recommendation_v1.md backend/stage5/resources/role_constructive_dissent_v1.md \
     backend/stage5/resources/catalog_v3.json backend/stage5/resources/catalog_v4.json \
     backend/stage5/resources/board_cedar_four_round_v3.json backend/stage5/resources/board_cedar_four_round_v5.json \
     backend/stage5/resources/rules_v3.md backend/stage5/resources/input_guide_v3.md backend/stage5/resources/format_v2.md \
     backend/stage5/resources/role_direct_recommendation_v2.md backend/stage5/resources/role_constructive_dissent_v2.md \
     backend/stage5/resources/catalog_v5.json backend/stage5/resources/rules_v4.md backend/stage5/resources/input_guide_v4.md \
     backend/stage5/resources/role_direct_recommendation_v3.md backend/stage5/resources/role_constructive_dissent_v3.md \
     backend/stage5/resources/format_v3.md \
     backend/stage5/resources/format_direct_recommendation_v1.md backend/stage5/resources/format_constructive_dissent_v1.md \
     backend/stage5/resources/
COPY backend/stage5/deploy/gunicorn.conf.py backend/stage5/deploy/

# Readable whatever file modes the checkout had. The quota file belongs on a persistent disk mounted at /data.
RUN chmod -R a+rX /app && useradd --uid 10001 --no-create-home --shell /usr/sbin/nologin clsr && mkdir /data && chown clsr /data
USER clsr
EXPOSE 10000
CMD ["gunicorn", "-c", "backend/stage5/deploy/gunicorn.conf.py", "backend.stage5.web:production()"]
