# commands

docker build -t shaungleme-backend .

docker tag shaungleme-backend:latest crpi-kkxuisbfs1bos2mq.cn-beijing.personal.cr.aliyuncs.com/shaungleme/backend:latest

docker push crpi-kkxuisbfs1bos2mq.cn-beijing.personal.cr.aliyuncs.com/shaungleme/backend:latest

docker pull crpi-kkxuisbfs1bos2mq.cn-beijing.personal.cr.aliyuncs.com/shaungleme/backend:latest

docker stop shaungleme-backend

docker run --rm -dp 80:80 --add-host=host.docker.internal:host-gateway -v shaungleme-dpkeys:/root/.aspnet/DataProtection-Keys --env-file .env.production --name shaungleme-backend crpi-kkxuisbfs1bos2mq.cn-beijing.personal.cr.aliyuncs.com/shaungleme/backend:latest --migrate

配置oss之后记得改esa的回源规则

ESA 缓存规则注意：后台路径 `/console-7f3a9c2d-ops*` 必须绕过缓存，部署后如果改过后台页面或鉴权相关逻辑，要刷新/预热清理这个路径的边缘缓存，避免把已登录用户的后台 HTML 缓存后直接返回给匿名访问。
