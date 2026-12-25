"""The one supported way to run the hosted service. One worker: replay memory and the call limit live in it."""

import os

bind = f"0.0.0.0:{os.environ.get('PORT', '10000')}"
workers = 1                 # never more; a second process refuses to start on the same quota file
worker_class = "gthread"
threads = 16                # web.THREADS
timeout = 60                # far beyond the 9-second provider limit
graceful_timeout = 20       # lets a running model call finish when the service is replaced
keepalive = 0               # one request per connection: an unread body is dropped with it
limit_request_line = 1024
limit_request_fields = 60
limit_request_field_size = 8190
control_socket_disable = True  # no management interface
accesslog = None            # no request, header or address log
errorlog = "-"
loglevel = "error"          # gunicorn's warnings name client addresses
capture_output = False
forwarded_allow_ips = "127.0.0.1"  # no forwarded header is trusted or read
