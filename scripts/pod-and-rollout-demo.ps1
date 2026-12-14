$ErrorActionPreference = 'Stop'

"Pod replacement demonstration" | Tee-Object -FilePath docs/pod-and-rollout.txt
$oldPod = kubectl -n scm-4220 get pod -l app=service-a -o jsonpath='{.items[0].metadata.name}'
"Deleting $oldPod" | Tee-Object -FilePath docs/pod-and-rollout.txt -Append
kubectl -n scm-4220 delete pod $oldPod | Tee-Object -FilePath docs/pod-and-rollout.txt -Append
kubectl -n scm-4220 wait --for=condition=Ready pod -l app=service-a --timeout=120s | Tee-Object -FilePath docs/pod-and-rollout.txt -Append

"Rolling update to 1.0.1" | Tee-Object -FilePath docs/pod-and-rollout.txt -Append
kubectl -n scm-4220 set image deployment/service-a service-a=scm-4220-service-a:1.0.1 | Tee-Object -FilePath docs/pod-and-rollout.txt -Append
kubectl -n scm-4220 set image deployment/service-b service-b=scm-4220-service-b:1.0.1 | Tee-Object -FilePath docs/pod-and-rollout.txt -Append
kubectl -n scm-4220 rollout status deployment/service-a --timeout=120s | Tee-Object -FilePath docs/pod-and-rollout.txt -Append
kubectl -n scm-4220 rollout status deployment/service-b --timeout=120s | Tee-Object -FilePath docs/pod-and-rollout.txt -Append
