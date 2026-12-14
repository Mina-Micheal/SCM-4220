pipeline {
  agent any
  stages {
	stage('Checkout') { steps { checkout scm } }
	stage('Build') { steps { sh 'dotnet build SCM-4220.sln' } }
	stage('Test') { steps { sh 'dotnet test SCM-4220.sln --no-build' } }
	stage('Docker Build') {
	  when { expression { currentBuild.currentResult == 'SUCCESS' } }
	  steps {
		sh 'docker build -f Dockerfile.service-a -t scm-4220-service-a:1.0.0 .'
		sh 'docker build -f Dockerfile.service-b -t scm-4220-service-b:1.0.0 .'
	  }
	}
	stage('Kind Load and Deploy') {
	  when { expression { currentBuild.currentResult == 'SUCCESS' } }
	  steps {
		sh 'kind load docker-image scm-4220-service-a:1.0.0 --name scm-4220'
		sh 'kind load docker-image scm-4220-service-b:1.0.0 --name scm-4220'
		sh 'kubectl apply -f k8s/namespace.yaml'
		sh 'kubectl apply -f k8s/service-a.yaml'
		sh 'kubectl apply -f k8s/service-b.yaml'
	  }
	}
  }
  post { failure { echo 'Pipeline stopped; Docker/Kubernetes stages only run after successful tests.' } }
}
