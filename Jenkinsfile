pipeline {
	agent any

	parameters {
		choice(
			name: 'TEST_MODE',
			choices: ['docker', 'host'],
			description: 'Run tests in Docker (default; avoids Windows Application Control) or on the agent host'
		)
	}

	stages {
		stage('Checkout') {
			steps {
				checkout scm
			}
		}

		stage('Build') {
			steps {
				powershell '''
					$ErrorActionPreference = 'Continue'
					dotnet build SCM-4220.sln
					$exitCode = $LASTEXITCODE
					if ($exitCode -ne 0) { throw "dotnet build failed with exit code $exitCode" }
				'''
			}
		}

		stage('Test') {
			steps {
				script {
					if (params.TEST_MODE == 'docker') {
						powershell '''
							$ErrorActionPreference = 'Continue'
							& '.\scripts\run-tests.ps1'
							$scriptSucceeded = $?
							$exitCode = $LASTEXITCODE
							if (-not $scriptSucceeded) { throw 'Docker test runner failed.' }
							if ($exitCode -ne 0) { throw "Docker test runner failed with exit code $exitCode" }
						'''
					} else {
						powershell '''
							$ErrorActionPreference = 'Continue'
							dotnet test SCM-4220.sln --no-build
							$exitCode = $LASTEXITCODE
							if ($exitCode -ne 0) { throw "Host tests failed with exit code $exitCode" }
						'''
					}
				}
			}
		}

		stage('Docker Build') {
			steps {
				powershell '''
					$ErrorActionPreference = 'Continue'
					docker build -f Dockerfile.service-a -t scm-4220-service-a:1.0.0 .
					$exitCode = $LASTEXITCODE
					if ($exitCode -ne 0) { throw "Service A image build failed with exit code $exitCode" }
					docker build -f Dockerfile.service-b -t scm-4220-service-b:1.0.0 .
					$exitCode = $LASTEXITCODE
					if ($exitCode -ne 0) { throw "Service B image build failed with exit code $exitCode" }
				'''
			}
		}

		stage('Kind Load and Deploy') {
			steps {
				powershell '''
					$ErrorActionPreference = 'Continue'
					& '.\scripts\kind-deploy.ps1' -ImageTag 1.0.0
					$scriptSucceeded = $?
					$exitCode = $LASTEXITCODE
					if (-not $scriptSucceeded) { throw 'kind-deploy.ps1 failed.' }
					if ($exitCode -ne 0) { throw "kind-deploy.ps1 failed with exit code $exitCode" }
				'''
			}
		}
	}

	post {
		failure {
			echo 'Pipeline stopped; later stages run only when the preceding stage succeeds.'
		}
	}
}
